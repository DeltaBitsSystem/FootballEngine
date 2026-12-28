namespace FootballEngine.Lab

open FootballEngine

open System
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.World

/// Fits the carrier's beliefs to what the engine does (BeliefAudit records the samples). Beliefs change the policy and
/// the policy changes the outcomes, so the fit is repeated, damped, until the parameters settle: the fixed point where
/// the players' expectations are the engine's own statistics. Physics and skill are tuned for realism; the beliefs
/// are never tuned by hand, they are refitted here after any change that moves outcomes.
module BeliefFit =

    type private Corpus =
        {
            Possessions: BeliefAudit.PossessionSample[]
            Shots: BeliefAudit.ShotSample[]
            /// Shots tried at every attacking moment, not only where a player chose one.
            Tried: WhatIf.Moment[]
            Passes: BeliefAudit.PassSample[]
            Carries: BeliefAudit.CarrySample[]
            Holds: BeliefAudit.HoldSample[]
            Crosses: BeliefAudit.CrossSample[]
            Clears: BeliefAudit.ClearSample[]
            ShotEvents: int
            Goals: int
            Matches: int
        }

    /// Matches the shots of one round are tried in.
    let private triedMatches = 48
    let private triedReplays = 2

    let private collect (cfg: BalanceConfig) (tried: WhatIf.Moment[]) (n: int) (seedBase: uint64) : Corpus =
        let played = MatchCorpus.beliefSamples cfg seedBase n

        { Possessions = played |> Array.collect (fun (r, _) -> r.Possessions.ToArray())
          Shots = played |> Array.collect (fun (r, _) -> r.Shots.ToArray())
          Tried = tried
          Passes = played |> Array.collect (fun (r, _) -> r.Passes.ToArray())
          Carries = played |> Array.collect (fun (r, _) -> r.Carries.ToArray())
          Holds = played |> Array.collect (fun (r, _) -> r.Holds.ToArray())
          Crosses = played |> Array.collect (fun (r, _) -> r.Crosses.ToArray())
          Clears = played |> Array.collect (fun (r, _) -> r.Clears.ToArray())
          ShotEvents = played |> Array.sumBy (fun (r, _) -> r.ShotEvents)
          Goals = played |> Array.sumBy snd
          Matches = n }

    /// A log likelihood over every sample, on every core: the fits spent longer than the matches they were fitted to.
    /// The blocks are fixed and added in order, so the sum does not depend on how the work was shared out.
    let private total (samples: 'T[]) (one: 'T -> float) =
        let size = 512
        let blocks = (samples.Length + size - 1) / size
        let sums = Array.zeroCreate<float> blocks

        System.Threading.Tasks.Parallel.For(
            0,
            blocks,
            fun b ->
                let mutable sum = 0.0

                for i in b * size .. min samples.Length ((b + 1) * size) - 1 do
                    sum <- sum + one samples[i]

                sums[b] <- sum
        )
        |> ignore

        Array.sum sums

    /// Grid points spaced evenly on a log scale: scales and lengths are positive and span an order of magnitude.
    let private logGrid (low: float) (high: float) (count: int) =
        [| for k in 0 .. count - 1 -> low * (high / low) ** (float k / float (count - 1)) |]

    let private bernoulli (p: float) (hit: bool) =
        let p = min (1.0 - 1e-9) (max 1e-9 p)
        if hit then log p else log (1.0 - p)

    /// Maximises `score` by golden-section searches along one parameter at a time, inside its bounds, repeated until
    /// a sweep no longer moves it. The likelihoods fitted here are smooth and close to concave in each parameter.
    let private ascend (bounds: (float * float)[]) (start: float[]) (score: float[] -> float) : float[] =
        let x = Array.mapi (fun i v -> min (snd bounds[i]) (max (fst bounds[i]) v)) start
        let ratio = (sqrt 5.0 - 1.0) / 2.0

        for _ in 1..10 do
            for i in 0 .. x.Length - 1 do
                let at v =
                    x[i] <- v
                    score x

                let mutable a, b = bounds[i]
                let mutable c = b - ratio * (b - a)
                let mutable d = a + ratio * (b - a)
                let mutable fc = at c
                let mutable fd = at d

                for _ in 1..40 do
                    if fc > fd then
                        b <- d
                        d <- c
                        fd <- fc
                        c <- b - ratio * (b - a)
                        fc <- at c
                    else
                        a <- c
                        c <- d
                        fc <- fd
                        d <- a + ratio * (b - a)
                        fd <- at d

                x[i] <- (a + b) / 2.0

        x

    /// Possession value floor + peak * exp(-d / decay) * share ** power by maximum likelihood: a grid over the first
    /// three at the current power, which keeps the search from a poor local optimum, then a joint ascent of all four.
    let private fitThreat (e: ExpectedValueConfig) (corpus: Corpus) =
        let likelihood (floor: float) (peak: float) (decay: float) (power: float) =
            total corpus.Possessions (fun s ->
                bernoulli (floor + peak * exp (-s.Distance / decay) * s.Share ** power) s.Scored)

        // One task per floor; the winner is then taken in grid order, so the result does not depend on the threads.
        let best =
            logGrid 0.0005 0.05 25
            |> Array.Parallel.map (fun floor ->
                let mutable best = (floor, nan, nan, -infinity)

                for peak in logGrid 0.005 1.0 40 do
                    for decay in logGrid 2.0 60.0 40 do
                        let sum = likelihood floor peak decay e.ThreatWidthPower
                        let _, _, _, bestScore = best

                        if sum > bestScore then
                            best <- (floor, peak, decay, sum)

                best)
            |> Array.maxBy (fun (_, _, _, sum) -> sum)

        let floor, peak, decay, _ = best

        let p =
            ascend
                [| (0.0005, 0.05); (0.005, 1.0); (2.0, 60.0); (0.0, 6.0) |]
                [| floor; peak; decay; e.ThreatWidthPower |]
                (fun p -> likelihood p[0] p[1] p[2] p[3])

        p[0], p[1], p[2], p[3]

    /// What the men in the way make of that value [open; goal side; pressed; held], by maximum likelihood over the same
    /// possessions with the spot's own value held at the fit above; `held` is the share of the settling already done.
    let private fitGuard (e: ExpectedValueConfig) (struct (floor, peak, decay, power)) (corpus: Corpus) =
        let samples =
            corpus.Possessions
            |> Array.map (fun s ->
                struct (floor + peak * exp (-s.Distance / decay) * s.Share ** power,
                        float s.GoalSide,
                        exp (-s.Nearest / float e.PressureRadius),
                        1.0 - exp (-s.Held / float e.ThreatSettleTime),
                        s.Scored))

        let score (p: float[]) =
            total samples (fun (struct (spot, goalSide, pressed, held, scored)) ->
                bernoulli (spot * exp (p[0] - p[1] * goalSide - p[2] * pressed - p[3] * held)) scored)

        ascend
            [| (-3.0, 3.0); (0.0, 1.0); (0.0, 5.0); (0.0, 5.0) |]
            [| e.ThreatOpen; e.ThreatGoalSide; e.ThreatPressed; e.ThreatHeld |]
            score

    /// The shooter's chance as MatchMath.xGFrom reads it, from the parameters [scale; angle power; finishing floor;
    /// pressure share; block share; turn share; reach].
    let private shotChance (e: ExpectedValueConfig) (p: float[]) (s: WhatIf.Moment) =
        let finisher = p[2] + (1.0 - p[2]) * s.Finishing / 60.0

        let openness =
            (1.0 - p[3] * min 1.0 (float s.Near / float e.ShotPressureCount))
            * pown (1.0 - p[4]) s.Blocked
            * (1.0 - p[5] * (1.0 - cos s.Turn) / 2.0)

        min
            1.0
            (p[0]
             * (max 0.0 s.Angle ** p[1])
             * exp (-s.Distance / p[6])
             * finisher
             * openness)

    /// The shot belief by maximum likelihood over shots tried at every attacking moment: goal angle, finishing, pressure,
    /// lane and turn together. The shots players chose cannot teach it: they only know the chances they already liked,
    /// and a man who believes the box is hopeless never finds out.
    let private fitShots (e: ExpectedValueConfig) (corpus: Corpus) =
        let score (p: float[]) =
            total corpus.Tried (fun s ->
                let chance = shotChance e p s

                s.ShotScored * bernoulli chance true
                + (1.0 - s.ShotScored) * bernoulli chance false)

        ascend
            [| (0.05, 3.0)
               (0.1, 6.0)
               (0.0, 1.0)
               (0.0, 1.0)
               (0.0, 0.95)
               (0.0, 1.0)
               (3.0, 200.0) |]
            [| e.ShotChanceScale
               e.ShotChanceAnglePower
               e.ShotFinishingFloor
               e.ShotPressureShare
               e.ShotBlockShare
               e.ShotTurnShare
               float e.ShotReach |]
            score

    /// What a shot brings beyond its own goal, less what the counter costs.
    let private fitFollowUp (corpus: Corpus) =
        corpus.Tried |> Array.averageBy (fun s -> s.ShotNet - s.ShotScored) |> max 0.0

    /// The carry belief [base; skill weight; pressure penalty; block penalty; crowd power] by maximum likelihood, and the metres a
    /// carry that kept the ball gained before the next decision.
    let private fitCarries (e: ExpectedValueConfig) (corpus: Corpus) =
        let score (p: float[]) =
            total corpus.Carries (fun s ->
                bernoulli
                    (p[0] + p[1] * (s.Dribbling - s.Tackling)
                     - (if s.Opponents = 0 then
                            0.0
                        else
                            p[2] * float s.Opponents ** p[4] + p[3] * float s.Blockers))
                    s.Kept)

        let fitted =
            ascend
                [| (0.0, 1.0); (0.0, 0.05); (0.0, 1.0); (0.0, 1.0); (0.0, 1.0) |]
                [| e.CarryKeepBase
                   e.CarrySkillWeight
                   e.CarryPressurePenalty
                   e.CarryBlockPenalty
                   e.CarryCrowdPower |]
                score

        let kept = corpus.Carries |> Array.filter _.Kept

        let advance =
            if kept.Length = 0 then
                float e.CarryAdvance
            else
                kept |> Array.averageBy _.Advance |> max 0.5

        fitted, advance

    /// The hold belief [loss at contact; range; support relief] by maximum likelihood over the balls taken.
    let private fitHolds (e: ExpectedValueConfig) (corpus: Corpus) =
        let score (p: float[]) =
            total corpus.Holds (fun s ->
                bernoulli
                    (p[3]
                     + p[0] * max 0.0 (1.0 - s.Nearest / p[4]) / (1.0 + s.Nearest / p[1])
                       * (if s.Supported then 1.0 - p[2] else 1.0))
                    s.Lost)

        ascend
            [| (0.0, 1.0); (0.5, 30.0); (0.0, 1.0); (0.0, 0.5); (5.0, 60.0) |]
            [| e.LossNear
               float e.LossRange
               e.SupportRelief
               e.LossFloor
               float e.LossReach |]
            score

    /// Below this many samples a belief keeps its value. A rare option fitted on one or two outcomes lands on a
    /// bound, the bound makes the option worthless, nobody chooses it again, and no data can ever correct it: one met
    /// cross that did not score set the header belief to zero and crosses and clearances vanished from the game.
    let private minimumSamples = 30

    /// The cross belief: the scale of the chance a team-mate meets it, by maximum likelihood, the share of met
    /// crosses that became goals, and the share of missed ones after which the crossing side still had the ball.
    let private fitCrosses (e: ExpectedValueConfig) (corpus: Corpus) =
        let score (p: float[]) =
            corpus.Crosses
            |> Array.sumBy (fun s -> bernoulli (p[0] * s.Crossing / 60.0) s.Met)

        let scale =
            if corpus.Crosses.Length < minimumSamples then
                e.CrossBaseSuccess
            else
                (ascend [| (0.0, 1.0) |] [| e.CrossBaseSuccess |] score)[0]

        let met = corpus.Crosses |> Array.filter _.Met

        let conversion =
            if met.Length < minimumSamples then
                e.HeaderConversion
            else
                float (met |> Array.filter _.Scored |> Array.length) / float met.Length

        let missed = corpus.Crosses |> Array.filter (fun s -> not s.Met)

        let retention =
            if missed.Length < minimumSamples then
                e.CrossRetention
            else
                float (missed |> Array.filter _.Retained |> Array.length) / float missed.Length

        scale, conversion, retention

    /// The share of the opponent's threat a clearance concedes, by maximum likelihood.
    let private fitClears (e: ExpectedValueConfig) (corpus: Corpus) =
        let score (p: float[]) =
            corpus.Clears
            |> Array.sumBy (fun s -> bernoulli (p[0] * s.Concession) s.Conceded)

        if corpus.Clears.Length < minimumSamples then
            e.ClearConcession
        else
            (ascend [| (0.0, 1.0) |] [| e.ClearConcession |] score)[0]

    /// Pass completion floor + (ceiling - floor) / (1 + scale / won), won = max 0 (margin - centre + steps * (passing - 60) / 40),
    /// by maximum likelihood: a grid that keeps the search from a poor local optimum, then a joint ascent. Passes are
    /// grouped by margin and whole points of Passing first, which keeps the grid fast.
    let private fitPasses (corpus: Corpus) =
        let groups =
            corpus.Passes
            |> Array.filter (fun p -> not p.Lofted)
            |> Array.groupBy (fun p -> p.Margin, int (round p.Passing))
            |> Array.map (fun ((margin, passing), ps) ->
                struct (float margin, float passing, float ps.Length, float (ps |> Array.filter _.Kept |> Array.length)))

        let likelihood (scale: float) (ceiling: float) (floor: float) (steps: float) (centre: float) =
            if floor >= ceiling then
                -infinity
            else
                let mutable total = 0.0

                for struct (margin, passing, n, hits) in groups do
                    let won = max 0.0 (margin - centre + steps * (passing - 60.0) / 40.0)

                    let p = floor + (ceiling - floor) * won / (won + scale)

                    let p = min (1.0 - 1e-9) (max 1e-9 p)
                    total <- total + hits * log p + (n - hits) * log (1.0 - p)

                total

        let mutable best = (nan, nan, nan, nan, nan, -infinity)

        for scale in logGrid 0.5 40.0 20 do
            for steps in [| 0.0; 3.0; 6.0; 12.0 |] do
                for centre in [| for k in 0..8 -> -1.0 + 0.5 * float k |] do
                    for ceiling in [| for k in 0..15 -> 0.7 + 0.02 * float k |] do
                        for floor in [| for k in 0..18 -> 0.05 * float k |] do
                            let sum = likelihood scale ceiling floor steps centre
                            let _, _, _, _, _, bestScore = best

                            if sum > bestScore then
                                best <- (scale, ceiling, floor, steps, centre, sum)

        let scale, ceiling, floor, steps, centre, _ = best

        let p =
            ascend
                [| (0.5, 40.0); (0.3, 1.0); (0.0, 0.95); (0.0, 40.0); (-10.0, 10.0) |]
                [| scale; ceiling; floor; steps; centre |]
                (fun p -> likelihood p[0] p[1] p[2] p[3] p[4])

        p[0], p[1], p[2], p[3], p[4]

    /// The air share that makes lofted passes arrive as often as believed, all of them together.
    let private fitAirShare (e: ExpectedValueConfig) (corpus: Corpus) =
        let air = corpus.Passes |> Array.filter _.Lofted

        if air.Length < 30 then
            e.PassAirShare
        else
            let kept = air |> Array.averageBy (fun p -> if p.Kept then 1.0 else 0.0)
            MatchMath.clamp 0.3 1.0 (e.PassAirShare * kept / (air |> Array.averageBy _.Believed))

    let private printBands (title: string) (bands: BeliefAudit.BandCheck[]) =
        printfn "  %s" title
        printfn "    %-12s %7s %9s %9s %7s" "distance" "count" "realised" "believed" "z"

        for b in bands do
            printfn "    %-12s %7d %9.4f %9.4f %7.2f" $"{b.Low}-{b.High}" b.Count b.Realised b.Believed b.Z

    let shotEdges = [| 0.0; 6.0; 11.0; 16.5; 25.0; 32.0; 1000.0 |]

    /// Where the decided shots go, per distance band: blocked, wide, saved, scored, as shares of the band's shots.
    let private outcomes (corpus: Corpus) =
        printfn "  shot outcomes"
        printfn "    %-12s %6s %8s %8s %8s %8s %9s" "distance" "shots" "blocked" "wide" "saved" "scored" "onTarget"

        for k in 0 .. shotEdges.Length - 2 do
            let band =
                corpus.Shots
                |> Array.filter (fun s -> s.Distance >= shotEdges[k] && s.Distance < shotEdges[k + 1])
                |> Array.map _.Result

            let share f =
                if band.Length = 0 then
                    0.0
                else
                    100.0 * float (band |> Array.filter f |> Array.length) / float band.Length

            printfn
                "    %-12s %6d %7.1f%% %7.1f%% %7.1f%% %7.1f%% %8.1f%%"
                $"{shotEdges[k]}-{shotEdges[k + 1]}"
                band.Length
                (share ((=) ShotResult.Blocked))
                (share ((=) ShotResult.OffTarget))
                (share ((=) (ShotResult.OnTarget true)))
                (share ((=) (ShotResult.OnTarget false)))
                (share (function
                    | ShotResult.OnTarget _ -> true
                    | _ -> false))

    let private summary (corpus: Corpus) =
        printfn
            "%d matches: shots %.1f goals %.2f per match; %d decided shots, %d possession samples"
            corpus.Matches
            (float corpus.ShotEvents / float corpus.Matches)
            (float corpus.Goals / float corpus.Matches)
            corpus.Shots.Length
            corpus.Possessions.Length

        printBands "possession value" (BeliefAudit.possessionBands corpus.Possessions)
        printBands "shot chance" (BeliefAudit.shotBands shotEdges corpus.Shots)
        outcomes corpus

        let failures =
            corpus.Passes
            |> Array.filter (fun p -> not p.Completed)
            |> Array.countBy _.Failure

        printfn "  failed passes by cause: %A" failures

        // The race margin is the passer's whole evidence; if completion does not rise with it, no curve over it
        // can be calibrated and the fault is in the margin, not the belief.
        printfn "  passes on the ground and through the air, by what the carrier believed"
        printfn "    %-18s %7s %9s %9s" "delivery" "count" "believed" "kept"

        for lofted in [ false; true ] do
            for low, high in [ (0.0, 0.7); (0.7, 0.8); (0.8, 0.9); (0.9, 1.0); (0.0, 1.0) ] do
                let band =
                    corpus.Passes
                    |> Array.filter (fun p -> p.Lofted = lofted && p.Believed >= low && p.Believed < high)

                if band.Length > 0 then
                    let kept = band |> Array.averageBy (fun p -> if p.Kept then 1.0 else 0.0)

                    printfn
                        "    %-6s %.1f-%.1f     %7d %9.3f %9.3f"
                        (if lofted then "air" else "ground")
                        low
                        high
                        band.Length
                        (band |> Array.averageBy _.Believed)
                        kept

        printfn "  passes by race margin (ticks the receiver wins by)"
        printfn "    %-10s %7s %9s %12s %10s %8s" "margin" "count" "complete" "intercepted" "teammate" "stopped"

        for low, high in
            [| (-1000, -1)
               (0, 0)
               (1, 2)
               (3, 5)
               (6, 10)
               (11, 20)
               (21, 40)
               (41, 1000) |] do
            let band =
                corpus.Passes |> Array.filter (fun p -> p.Margin >= low && p.Margin <= high)

            let share f =
                if band.Length = 0 then
                    0.0
                else
                    100.0 * float (band |> Array.filter f |> Array.length) / float band.Length

            printfn
                "    %-10s %7d %8.1f%% %11.1f%% %9.1f%% %7.1f%%"
                $"{low}..{high}"
                band.Length
                (share _.Completed)
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Intercepted))
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.TouchedByTeammate))
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Stopped))

        printfn "  ground passes by race margin, believed against kept"
        printfn "    %-10s %7s %9s %9s" "margin" "count" "believed" "kept"

        for low, high in
            [| (-1000, -1)
               (0, 0)
               (1, 2)
               (3, 5)
               (6, 10)
               (11, 15)
               (16, 20)
               (21, 30)
               (31, 40)
               (41, 60)
               (61, 1000) |] do
            let band =
                corpus.Passes
                |> Array.filter (fun p -> not p.Lofted && p.Margin >= low && p.Margin <= high)

            if band.Length > 0 then
                printfn
                    "    %-10s %7d %9.3f %9.3f"
                    $"{low}..{high}"
                    band.Length
                    (band |> Array.averageBy _.Believed)
                    (band |> Array.averageBy (fun p -> if p.Kept then 1.0 else 0.0))

        printfn "  ball taken: loss by the nearest opponent's distance, believed against lost"

        for supported in [| false; true |] do
            for low, high in Array.pairwise [| 0.0; 1.0; 2.0; 3.0; 4.0; 6.0; 8.0; 10.0; 13.0; 17.0; 25.0; 100.0 |] do
                let band =
                    corpus.Holds
                    |> Array.filter (fun h -> h.Supported = supported && h.Nearest >= low && h.Nearest < high)

                if band.Length > 0 then
                    printfn
                        "    %-10s %-5b %7d %9.4f %9.4f"
                        $"{low}-{high}"
                        supported
                        band.Length
                        (band |> Array.averageBy _.Believed)
                        (band |> Array.averageBy (fun h -> if h.Lost then 1.0 else 0.0))

        // Where along the planned line the passes the race calls safe (margin above 20) ended.
        printfn "  safe passes (margin > 20) by where they ended, as a share of the planned length"
        printfn "    %-10s %7s %9s %12s %10s %8s" "reach" "count" "complete" "intercepted" "teammate" "stopped"

        for low, high in
            [| (-10.0, 0.25)
               (0.25, 0.5)
               (0.5, 0.75)
               (0.75, 0.95)
               (0.95, 1.05)
               (1.05, 1.3)
               (1.3, 2.0)
               (2.0, 100.0) |] do
            let band =
                corpus.Passes
                |> Array.filter (fun p -> p.Margin > 20 && p.Reach >= low && p.Reach < high)

            let share f =
                if band.Length = 0 then
                    0.0
                else
                    100.0 * float (band |> Array.filter f |> Array.length) / float band.Length

            printfn
                "    %-10s %7d %8.1f%% %11.1f%% %9.1f%% %7.1f%%"
                $"{low}..{high}"
                band.Length
                (share _.Completed)
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Intercepted))
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.TouchedByTeammate))
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Stopped))

        printfn "  safe passes past the lead point (reach > 1.05) by the receiver's closest approach to the ball"
        printfn "    %-10s %7s %9s %12s %8s" "closest m" "count" "complete" "intercepted" "stopped"

        for low, high in [| (0.0, 0.5); (0.5, 1.0); (1.0, 2.0); (2.0, 4.0); (4.0, 8.0); (8.0, 1000.0) |] do
            let band =
                corpus.Passes
                |> Array.filter (fun p ->
                    p.Margin > 20
                    && p.Reach >= 1.05
                    && p.ReceiverClosest >= low
                    && p.ReceiverClosest < high)

            let share f =
                if band.Length = 0 then
                    0.0
                else
                    100.0 * float (band |> Array.filter f |> Array.length) / float band.Length

            printfn
                "    %-10s %7d %8.1f%% %11.1f%% %7.1f%%"
                $"{low}..{high}"
                band.Length
                (share _.Completed)
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Intercepted))
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Stopped))

        printfn "  safe passes (margin > 20) by the receiver's first touch"
        printfn "    %-32s %7s %9s %12s %8s" "first touch" "count" "complete" "intercepted" "stopped"

        let touchKinds: (string * (BeliefAudit.PassSample -> bool))[] =
            [| for lofted in [ false; true ] do
                   for low, high in [ (0.0, 0.5); (0.5, 1.5); (1.5, 1000.0) ] do
                       sprintf "none, %s, closest %.1f-%.0f" (if lofted then "air" else "ground") low high,
                       (fun (p: BeliefAudit.PassSample) ->
                           p.FirstTouch.IsNone
                           && p.Lofted = lofted
                           && p.ReceiverClosest >= low
                           && p.ReceiverClosest < high)
               for trap in [ true; false ] do
                   for low, high in [ (0.0, 4.0); (4.0, 8.0); (8.0, 12.0); (12.0, 100.0) ] do
                       let label = sprintf "%s %.0f-%.0f m/s" (if trap then "trap" else "no trap") low high

                       label,
                       (fun (p: BeliefAudit.PassSample) ->
                           match p.FirstTouch with
                           | ValueSome(struct (t, v, _)) -> t = trap && v >= low && v < high
                           | ValueNone -> false) |]

        for label, f in touchKinds do
            let band = corpus.Passes |> Array.filter (fun p -> p.Margin > 20 && f p)

            let share g =
                if band.Length = 0 then
                    0.0
                else
                    100.0 * float (band |> Array.filter g |> Array.length) / float band.Length

            printfn
                "    %-32s %7d %8.1f%% %11.1f%% %7.1f%%"
                label
                band.Length
                (share _.Completed)
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Intercepted))
                (share (fun p -> p.Failure = BeliefAudit.PassFailure.Stopped))

        printfn "  trapped receptions by the part of the body and the incoming speed"
        printfn "    %-24s %7s %9s" "surface, speed" "count" "complete"

        for surface in
            [ ContactSurface.ContactFoot
              ContactSurface.ContactLeg
              ContactSurface.ContactTorso
              ContactSurface.ContactHead
              ContactSurface.ContactHand
              ContactSurface.ContactBall ] do
            for low, high in [ (0.0, 8.0); (8.0, 12.0); (12.0, 16.0); (16.0, 20.0); (20.0, 100.0) ] do
                let band =
                    corpus.Passes
                    |> Array.filter (fun p ->
                        match p.FirstTouch with
                        | ValueSome(struct (true, v, s)) -> s = surface && v >= low && v < high
                        | _ -> false)

                if band.Length > 0 then
                    printfn
                        "    %-24s %7d %8.1f%%"
                        (sprintf "%A %.0f-%.0f" surface low high)
                        band.Length
                        (100.0 * float (band |> Array.filter _.Completed |> Array.length)
                         / float band.Length)

        printfn
            "  passes %d: to their man %.3f, kept by the side %.3f"
            corpus.Passes.Length
            (corpus.Passes |> Array.averageBy (fun p -> if p.Completed then 1.0 else 0.0))
            (corpus.Passes |> Array.averageBy (fun p -> if p.Kept then 1.0 else 0.0))

        printBands
            "pass kept by the side (bands of believed completion)"
            (BeliefAudit.passBands [| 0.0; 0.5; 0.6; 0.7; 0.8; 0.9; 0.95; 1.01 |] corpus.Passes)

        let chances = [| 0.0; 0.05; 0.1; 0.2; 0.3; 0.5; 0.7; 0.8; 0.9; 0.95; 1.01 |]

        printBands
            "carry keeps the ball to the next decision (bands of believed keep)"
            (BeliefAudit.reliability
                chances
                (corpus.Carries |> Array.map _.Believed)
                (corpus.Carries |> Array.map _.Kept))

        let kept = corpus.Carries |> Array.filter _.Kept

        if kept.Length > 0 then
            printfn "  carries that kept the ball gained %.2f m toward goal" (kept |> Array.averageBy _.Advance)

        printBands
            "ball taken is lost before the next touch (bands of believed loss)"
            (BeliefAudit.reliability chances (corpus.Holds |> Array.map _.Believed) (corpus.Holds |> Array.map _.Lost))

        printBands
            "cross met by a team-mate (bands of believed chance)"
            (BeliefAudit.reliability
                chances
                (corpus.Crosses |> Array.map _.Believed)
                (corpus.Crosses |> Array.map _.Met))

        let met = corpus.Crosses |> Array.filter _.Met

        printfn
            "  crosses %d, met %d, goals from met crosses %d"
            corpus.Crosses.Length
            met.Length
            (met |> Array.filter _.Scored |> Array.length)

        let missed = corpus.Crosses |> Array.filter (fun c -> not c.Met)

        printfn
            "  missed crosses %d, kept by the attack %.3f; believed met %.3f, met %.3f"
            missed.Length
            (float (missed |> Array.filter _.Retained |> Array.length)
             / float (max 1 missed.Length))
            (corpus.Crosses |> Array.averageBy _.Believed)
            (float met.Length / float (max 1 corpus.Crosses.Length))

        printfn
            "  clearances %d: believed goals conceded %.2f, conceded %d"
            corpus.Clears.Length
            (corpus.Clears |> Array.sumBy _.Believed)
            (corpus.Clears |> Array.filter _.Conceded |> Array.length)

    /// Audits the beliefs and the shot outcomes of `n` corpus matches without fitting anything.
    let report (cfg: BalanceConfig) (n: int) (seedBase: uint64) = summary (collect cfg [||] n seedBase)

    let private overrides (cfg: BalanceConfig) =
        let e = cfg.ExpectedValue

        let fields =
            [ "ThreatFloor", e.ThreatFloor
              "ThreatPeak", e.ThreatPeak
              "ThreatDecay", float e.ThreatDecay
              "ThreatWidthPower", e.ThreatWidthPower
              "ThreatOpen", e.ThreatOpen
              "ThreatGoalSide", e.ThreatGoalSide
              "ThreatPressed", e.ThreatPressed
              "ThreatHeld", e.ThreatHeld
              "ShotChanceScale", e.ShotChanceScale
              "ShotChanceAnglePower", e.ShotChanceAnglePower
              "ShotFinishingFloor", e.ShotFinishingFloor
              "ShotPressureShare", e.ShotPressureShare
              "ShotBlockShare", e.ShotBlockShare
              "ShotTurnShare", e.ShotTurnShare
              "ShotReach", float e.ShotReach
              "ShotFollowUp", e.ShotFollowUp
              "PassMarginScale", e.PassMarginScale
              "PassCompletionCeiling", e.PassCompletionCeiling
              "PassCompletionFloor", e.PassCompletionFloor
              "PassAirShare", e.PassAirShare
              "PassSkillSteps", e.PassSkillSteps
              "PassMarginStart", e.PassMarginStart
              "CarryKeepBase", e.CarryKeepBase
              "CarrySkillWeight", e.CarrySkillWeight
              "CarryPressurePenalty", e.CarryPressurePenalty
              "CarryCrowdPower", e.CarryCrowdPower
              "CarryBlockPenalty", e.CarryBlockPenalty
              "CarryAdvance", float e.CarryAdvance
              "LossNear", e.LossNear
              "LossFloor", e.LossFloor
              "LossRange", float e.LossRange
              "LossReach", float e.LossReach
              "SupportRelief", e.SupportRelief
              "CrossBaseSuccess", e.CrossBaseSuccess
              "HeaderConversion", e.HeaderConversion
              "CrossRetention", e.CrossRetention
              "ClearConcession", e.ClearConcession ]

        fields
        |> List.map (fun (name, value) -> sprintf "--set ExpectedValue.%s=%.5g" name value)
        |> String.concat " "

    /// `rounds` rounds of: play `n` corpus matches with the current beliefs, fit both beliefs to what happened, move
    /// halfway toward the fit. Prints each round and the final values as overrides.
    let run (cfg: BalanceConfig) (n: int) (rounds: int) (seedBase: uint64) =
        let mutable current = cfg
        // What a tried shot brings does not depend on who would have chosen it, so every round adds matches of its own
        // to those before. A single round holds about a hundred goals, too few: its fit swung between sides that shot
        // 23 and 44 times a match.
        let mutable tried: WhatIf.Moment[] = [||]

        for round in 1..rounds do
            if round > 1 then
                printfn "round %d plays: %s" round (overrides current)

            let triedBase = seedBase + uint64 ((round - 1) * triedMatches) * 1013UL
            tried <- Array.append tried (WhatIf.shots current triedBase triedMatches triedReplays)
            let corpus = collect current tried n seedBase
            let e = current.ExpectedValue
            printf "round %d: " round
            summary corpus
            let floor, peak, threatDecay, widthPower = fitThreat e corpus
            let guard = fitGuard e (struct (floor, peak, threatDecay, widthPower)) corpus
            let shot = fitShots e corpus
            let followUp = fitFollowUp corpus
            let passScale, ceiling, passFloor, steps, centre = fitPasses corpus
            let airShare = fitAirShare e corpus
            let carry, advance = fitCarries e corpus
            let hold = fitHolds e corpus
            let crossScale, conversion, retention = fitCrosses e corpus
            let clear = fitClears e corpus

            printfn "  shots tried: chance, what is believed and what follows, by distance"

            for low, high in Array.pairwise [| 0.0; 9.0; 14.0; 20.0; 25.0; 32.0; 40.0; 60.0 |] do
                let band =
                    corpus.Tried |> Array.filter (fun m -> m.Distance >= low && m.Distance < high)

                if band.Length > 0 then
                    printfn
                        "    %-10s %6d  scored %.4f  fitted %.4f  follows %+.4f"
                        $"{low}-{high}"
                        band.Length
                        (band |> Array.averageBy _.ShotScored)
                        (band |> Array.averageBy (shotChance e shot))
                        (band |> Array.averageBy (fun m -> m.ShotNet - m.ShotScored))

            printfn "  shots tried within 25 m: chance by the angle the goal is seen at (rad), and what was believed"

            for low, high in Array.pairwise [| 0.0; 0.05; 0.1; 0.15; 0.2; 0.3; 0.4; 0.6; 3.2 |] do
                let band =
                    corpus.Tried
                    |> Array.filter (fun m -> m.Distance < 25.0 && m.Angle >= low && m.Angle < high)

                if band.Length > 0 then
                    printfn
                        "    %-10s %6d  scored %.4f  fitted %.4f  mean distance %.1f"
                        $"{low}-{high}"
                        band.Length
                        (band |> Array.averageBy _.ShotScored)
                        (band |> Array.averageBy (shotChance e shot))
                        (band |> Array.averageBy _.Distance)

            printfn
                "  fit: threat with men in the way: open %.2f goal side %.3f pressed %.2f held %.2f"
                guard[0]
                guard[1]
                guard[2]
                guard[3]

            printfn
                "  fit: threat floor %.4f peak %.4f decay %.1f m width %.2f | shot scale %.3f angle power %.2f finishing floor %.2f pressure %.2f block %.2f turn %.2f reach %.1f m follow-up %.4f"
                floor
                peak
                threatDecay
                widthPower
                shot[0]
                shot[1]
                shot[2]
                shot[3]
                shot[4]
                shot[5]
                shot[6]
                followUp

            printfn
                "  fit: pass scale %.2f ceiling %.3f floor %.3f skill steps %.1f centre %.2f"
                passScale
                ceiling
                passFloor
                steps
                centre

            printfn
                "  fit: carry base %.3f skill %.4f pressure %.4f crowd %.2f block %.3f advance %.2f m | hold near %.3f range %.1f m relief %.2f floor %.3f"
                carry[0]
                carry[1]
                carry[2]
                carry[4]
                carry[3]
                advance
                hold[0]
                hold[1]
                hold[2]
                hold[3]

            printfn
                "  fit: cross met %.3f header conversion %.3f retention %.3f | clearance concession %.3f"
                crossScale
                conversion
                retention
                clear

            // Half a step on a log scale: the policy reacts to the beliefs, and a full step swings between a side
            // that never shoots and one that shoots from anywhere. Shares that can be zero move arithmetically, where
            // a geometric step would never leave zero.
            // The shot is the exception: tried everywhere, its outcomes do not depend on who chose it, so it is taken whole.
            let halfway (a: float) (b: float) = sqrt (a * b)
            let mean (a: float) (b: float) = 0.5 * (a + b)
            let nextCeiling = halfway e.PassCompletionCeiling ceiling

            current <-
                { current with
                    ExpectedValue =
                        { e with
                            ThreatFloor = halfway e.ThreatFloor floor
                            ThreatPeak = halfway e.ThreatPeak peak
                            ThreatDecay = halfway (float e.ThreatDecay) threatDecay * 1.0<meter>
                            ThreatWidthPower = mean e.ThreatWidthPower widthPower
                            ThreatOpen = mean e.ThreatOpen guard[0]
                            ThreatGoalSide = mean e.ThreatGoalSide guard[1]
                            ThreatPressed = mean e.ThreatPressed guard[2]
                            ThreatHeld = mean e.ThreatHeld guard[3]
                            ShotChanceScale = shot[0]
                            ShotChanceAnglePower = shot[1]
                            ShotFinishingFloor = shot[2]
                            ShotPressureShare = shot[3]
                            ShotBlockShare = shot[4]
                            ShotTurnShare = shot[5]
                            ShotReach = shot[6] * 1.0<meter>
                            ShotFollowUp = followUp
                            PassMarginScale = halfway e.PassMarginScale passScale
                            PassCompletionCeiling = nextCeiling
                            PassCompletionFloor = min (mean e.PassCompletionFloor passFloor) (nextCeiling - 0.01)
                            PassAirShare = mean e.PassAirShare airShare
                            PassSkillSteps = mean e.PassSkillSteps steps
                            PassMarginStart = mean e.PassMarginStart centre
                            CarryKeepBase = mean e.CarryKeepBase carry[0]
                            CarrySkillWeight = mean e.CarrySkillWeight carry[1]
                            CarryPressurePenalty = mean e.CarryPressurePenalty carry[2]
                            CarryCrowdPower = mean e.CarryCrowdPower carry[4]
                            CarryBlockPenalty = mean e.CarryBlockPenalty carry[3]
                            CarryAdvance = halfway (float e.CarryAdvance) advance * 1.0<meter>
                            LossNear = mean e.LossNear hold[0]
                            LossFloor = mean e.LossFloor hold[3]
                            LossRange = halfway (float e.LossRange) hold[1] * 1.0<meter>
                            LossReach = halfway (float e.LossReach) hold[4] * 1.0<meter>
                            SupportRelief = mean e.SupportRelief hold[2]
                            CrossBaseSuccess = mean e.CrossBaseSuccess crossScale
                            HeaderConversion = mean e.HeaderConversion conversion
                            CrossRetention = mean e.CrossRetention retention
                            ClearConcession = mean e.ClearConcession clear } }

        printfn "beliefs: %s" (overrides current)
