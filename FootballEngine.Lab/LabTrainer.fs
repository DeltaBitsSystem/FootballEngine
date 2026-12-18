namespace FootballEngine.Lab

open System
open System.Diagnostics
open System.Globalization
open System.IO
open Microsoft.FSharp.Reflection
open FootballEngine.Core.Match

/// Evolutionary policy & stat-balance optimizer (Sep-CMA-ES) over BalanceConfig.
/// Evaluates candidates with Common Random Numbers on a 4-axis judge:
///   1) CollectiveAudit quality score (mirror flat-70 matches)
///   2) Validator league realism guardrails
///   3) StyleMatrix tactical spread (on validation)
///   4) AttributeAudit gap & dominance ratio (for the `stats` preset)
module LabTrainer =

    type ParamSpec = { Path: string; Lo: float; Hi: float }

    type Preset =
        | Collective
        | Stats

    let private collectiveSpecs: ParamSpec[] =
        [| { Path = "ContactAction.LooseTouchDistance"
             Lo = 0.10
             Hi = 0.65 }
           { Path = "ContactAction.FootReach"
             Lo = 0.55
             Hi = 1.15 }
           { Path = "Actions.DecisionSoftmaxTemperature"
             Lo = 0.05
             Hi = 0.22 }
           { Path = "Actions.MemoryDuelWeight"
             Lo = 0.00
             Hi = 0.50 }
           { Path = "Actions.MemoryPassFailWeight"
             Lo = 0.05
             Hi = 0.45 }
           { Path = "Actions.ShotErrorBase"
             Lo = 0.03
             Hi = 0.15 }
           { Path = "Actions.ShotErrorSkill"
             Lo = 0.05
             Hi = 0.30 }
           { Path = "CollectiveAttack.ProgressReward"
             Lo = 0.10
             Hi = 1.00 }
           { Path = "CollectiveAttack.SpaceReward"
             Lo = 0.02
             Hi = 0.50 }
           { Path = "CollectiveAttack.ConnectionReward"
             Lo = 0.02
             Hi = 0.50 }
           { Path = "CollectiveAttack.CooperationWeight"
             Lo = 0.05
             Hi = 0.60 }
           { Path = "DefensiveTransition.ContainDistance"
             Lo = 0.80
             Hi = 2.50 }
           { Path = "DefensiveTransition.EngageSupportRadius"
             Lo = 4.00
             Hi = 14.00 }
           { Path = "Positioning.SupportForwardDistance"
             Lo = 2.00
             Hi = 8.00 }
           { Path = "Positioning.SupportLateralDistance"
             Lo = 4.00
             Hi = 14.00 }
           { Path = "Positioning.FreeBallPull"
             Lo = 0.15
             Hi = 0.65 }
           { Path = "TacticalTradeoffs.TempoCounterUrgencyShift"
             Lo = 0.05
             Hi = 0.80 } |]

    let private statsSpecs: ParamSpec[] =
        [| { Path = "Actions.ShotErrorSkill"
             Lo = 0.05
             Hi = 0.30 }
           { Path = "Actions.ShotMisHitSkill"
             Lo = 0.10
             Hi = 0.50 }
           { Path = "Actions.ShotPressureError"
             Lo = 0.05
             Hi = 0.60 }
           { Path = "Actions.CrossQualitySkillGain"
             Lo = 0.001
             Hi = 0.020 }
           { Path = "Actions.DribbleBaseSuccess"
             Lo = 0.25
             Hi = 0.75 }
           { Path = "Actions.TackleBaseSuccess"
             Lo = 0.25
             Hi = 0.75 }
           { Path = "Keeper.ReactionSkill"
             Lo = 0.04
             Hi = 0.30 }
           { Path = "ContactAction.BlockReactionSkill"
             Lo = 0.02
             Hi = 0.20 }
           { Path = "Actions.CognitiveFatigueSteepness"
             Lo = 0.50
             Hi = 4.00 } |]

    let rec private readPath (value: obj) (path: string list) : float =
        match path with
        | [] -> failwith "empty path"
        | field :: rest ->
            let kind = value.GetType()
            let fields = FSharpType.GetRecordFields(kind, true)

            match fields |> Array.tryFindIndex (fun p -> p.Name = field) with
            | None -> failwithf "BalanceConfig path missing: %s" field
            | Some idx ->
                let next = FSharpValue.GetRecordFields(value, true)[idx]

                match rest with
                | [] ->
                    match next with
                    | :? float as v -> v
                    | :? float32 as v -> float v
                    | :? int as v -> float v
                    | other -> failwithf "Unsupported field type %s for %s" (other.GetType().Name) field
                | _ -> readPath next rest

    let private applyVector
        (baseCfg: BalanceConfig)
        (specs: ParamSpec[])
        (vec: float[])
        : Result<BalanceConfig, string> =
        let mutable current = baseCfg
        let mutable err: string option = None

        for i in 0 .. specs.Length - 1 do
            if err.IsNone then
                let clamped = max specs[i].Lo (min specs[i].Hi vec[i])

                let assignment =
                    sprintf "%s=%s" specs[i].Path (clamped.ToString("G6", CultureInfo.InvariantCulture))

                match Overrides.apply current assignment with
                | Ok next -> current <- next
                | Error e -> err <- Some e

        match err with
        | Some e -> Error e
        | None ->
            match ConfigValidation.validateAll current with
            | Ok() -> Ok current
            | Error errors -> Error(String.concat "; " errors)

    type private EvalResult =
        { Fitness: float
          CollectiveScore: float
          ValidatorError: float
          ExtraInfo: string }

    let private evalCollective (cfg: BalanceConfig) (seedBase: uint64) (matches: int) : EvalResult =
        let cm = CollectiveAudit.measure true 70.0f cfg seedBase matches
        let cScore = CollectiveAudit.score cm
        let vm = Validator.validate cfg (seedBase + 503UL) matches
        let vErr = ErrorCalculator.error vm
        // Higher is better: collective score [0..100] minus strong guardrail penalty for league drift.
        let fitness = cScore - 6.0 * vErr

        { Fitness = fitness
          CollectiveScore = cScore
          ValidatorError = vErr
          ExtraInfo =
            sprintf
                "hold=%.2fs pass/drib=%.2f contest=%.1f%% counterShots=%.2f onTarget=%.1f%%"
                cm.AvgHoldSec
                cm.PassToDribbleRatio
                cm.ContestRatePct
                cm.CounterShotsPerMatch
                cm.OnTargetPct }

    let private evalStats (cfg: BalanceConfig) (seedBase: uint64) (matches: int) : EvalResult =
        let nLegs = max 2 (matches / 2)
        let audit = AttributeAudit.measure cfg seedBase nLegs
        let g85_70 = audit.Gaps[0].PointsPerMatch
        let g70_55 = audit.Gaps[1].PointsPerMatch
        let g85_55 = audit.Gaps[2].PointsPerMatch

        // Ideal strength curve: +15 -> ~2.15 pts/m, +30 -> ~2.65 pts/m, low dominance ratio (<= 2.5).
        let gapPenalty =
            abs (g85_70 - 2.15) * 18.0
            + abs (g70_55 - 2.15) * 18.0
            + abs (g85_55 - 2.65) * 12.0

        let domPenalty = max 0.0 (audit.DominanceRatio - 2.2) * 15.0
        let tierPenalty = max 0.0 (30.0 - audit.MidTierOnTargetPct) * 1.5
        let vm = Validator.validate cfg (seedBase + 503UL) matches
        let vErr = ErrorCalculator.error vm
        let fitness = 100.0 - gapPenalty - domPenalty - tierPenalty - 6.0 * vErr

        { Fitness = fitness
          CollectiveScore = 100.0 - gapPenalty - domPenalty
          ValidatorError = vErr
          ExtraInfo =
            sprintf
                "85v70=%.2f 70v55=%.2f dom=%.2f midOnT=%.1f%%"
                g85_70
                g70_55
                audit.DominanceRatio
                audit.MidTierOnTargetPct }

    let private nextGaussian (rng: Random) : float =
        let u1 = max 1e-12 (rng.NextDouble())
        let u2 = rng.NextDouble()
        sqrt (-2.0 * log u1) * cos (2.0 * Math.PI * u2)

    let run
        (preset: Preset)
        (baseCfg: BalanceConfig)
        (gens: int)
        (popSize: int)
        (matchesPerEval: int)
        (seedBase: uint64)
        (refitBeliefs: bool)
        : int =
        let specs =
            match preset with
            | Collective -> collectiveSpecs
            | Stats -> statsSpecs

        let presetName =
            match preset with
            | Collective -> "collective"
            | Stats -> "stats"

        let evalFn =
            match preset with
            | Collective -> evalCollective
            | Stats -> evalStats

        let dim = specs.Length
        let lam = max 4 (if popSize % 2 = 0 then popSize else popSize + 1)
        let mu = lam / 2

        let rawWeights =
            [| for i in 0 .. mu - 1 -> log (float mu + 0.5) - log (float (i + 1)) |]

        let wSum = Array.sum rawWeights
        let weights = rawWeights |> Array.map (fun w -> w / wSum)
        let muEff = 1.0 / (weights |> Array.sumBy (fun w -> w * w))

        // Standard Sep-CMA-ES learning rates.
        let cc = (4.0 + muEff / float dim) / (float dim + 4.0 + 2.0 * muEff / float dim)
        let cs = (muEff + 2.0) / (float dim + muEff + 5.0)
        let c1 = 2.0 / ((float dim + 1.3) ** 2.0 + muEff)

        let cmu =
            min (1.0 - c1) (2.0 * (muEff - 2.0 + 1.0 / muEff) / ((float dim + 2.0) ** 2.0 + muEff))

        let damps =
            1.0 + 2.0 * max 0.0 (sqrt ((muEff - 1.0) / (float dim + 1.0)) - 1.0) + cs

        let chiN =
            sqrt (float dim)
            * (1.0 - 1.0 / (4.0 * float dim) + 1.0 / (21.0 * float (dim * dim)))

        // Normalize parameters to [0..1] inside [Lo..Hi].
        let toUnit i v =
            (v - specs[i].Lo) / (specs[i].Hi - specs[i].Lo)

        let fromUnit i u =
            specs[i].Lo + max 0.0 (min 1.0 u) * (specs[i].Hi - specs[i].Lo)

        let mean =
            Array.init dim (fun i -> toUnit i (readPath (box baseCfg) (specs[i].Path.Split('.') |> List.ofArray)))

        let diagC = Array.create dim 1.0
        let pc = Array.create dim 0.0
        let ps = Array.create dim 0.0
        let mutable sigma = 0.16

        let valSeed = seedBase + 10007UL
        let heldoutSeed = 4660UL

        let outDir =
            Path.Combine("artifacts", "lab", sprintf "%s-%s" (DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")) presetName)

        Directory.CreateDirectory outDir |> ignore
        let historyPath = Path.Combine(outDir, "history.csv")
        File.WriteAllText(historyPath, "gen,best_train_fitness,val_fitness,collective_score,val_error,info\n")

        let sw = Stopwatch.StartNew()
        let baseEval = evalFn baseCfg seedBase matchesPerEval
        let baseVal = evalFn baseCfg valSeed matchesPerEval

        printfn "== LabTrainer (%s, dim=%d, gens=%d, pop=%d, matches=%d) ==" presetName dim gens lam matchesPerEval

        printfn
            "  baseline train=%.2f (coll=%.1f err=%.2f) | val=%.2f (%s)"
            baseEval.Fitness
            baseEval.CollectiveScore
            baseEval.ValidatorError
            baseVal.Fitness
            baseVal.ExtraInfo

        let mutable bestVec = mean |> Array.mapi fromUnit
        let mutable bestCfg = baseCfg
        let mutable bestValFitness = baseVal.Fitness
        let rng = Random(int (seedBase &&& 0x7FFFFFFFUL))

        for gen in 1..gens do
            let half = lam / 2
            let zHalf = Array.init half (fun _ -> Array.init dim (fun _ -> nextGaussian rng))

            let candidates =
                [| for k in 0 .. lam - 1 do
                       let z =
                           if k < half then
                               zHalf[k]
                           else
                               zHalf[k - half] |> Array.map (fun v -> -v)

                       let u =
                           Array.init dim (fun i -> max 0.0 (min 1.0 (mean[i] + sigma * sqrt diagC[i] * z[i])))

                       let raw = Array.init dim (fun i -> fromUnit i u[i])

                       let eval =
                           match applyVector baseCfg specs raw with
                           | Ok candCfg -> evalFn candCfg (seedBase + uint64 (gen * 131)) matchesPerEval
                           | Error _ ->
                               { Fitness = -1e6
                                 CollectiveScore = 0.0
                                 ValidatorError = 1e3
                                 ExtraInfo = "invalid" }

                       (u, z, raw, eval) |]

            let sorted = candidates |> Array.sortByDescending (fun (_, _, _, e) -> e.Fitness)
            let oldMean = Array.copy mean

            for i in 0 .. dim - 1 do
                let mutable m = 0.0

                for k in 0 .. mu - 1 do
                    let u, _, _, _ = sorted[k]
                    m <- m + weights[k] * u[i]

                mean[i] <- max 0.0 (min 1.0 m)

            // Update evolution paths and diagonal covariance.
            let mutable psNormSq = 0.0

            for i in 0 .. dim - 1 do
                let step = (mean[i] - oldMean[i]) / max 1e-9 sigma
                ps[i] <- (1.0 - cs) * ps[i] + sqrt (cs * (2.0 - cs) * muEff) * step / sqrt diagC[i]
                psNormSq <- psNormSq + ps[i] * ps[i]

            let hsig =
                if
                    sqrt psNormSq / sqrt (1.0 - (1.0 - cs) ** (2.0 * float gen)) < (1.4 + 2.0 / (float dim + 1.0))
                                                                                   * chiN
                then
                    1.0
                else
                    0.0

            for i in 0 .. dim - 1 do
                let step = (mean[i] - oldMean[i]) / max 1e-9 sigma
                pc[i] <- (1.0 - cc) * pc[i] + hsig * sqrt (cc * (2.0 - cc) * muEff) * step

                let mutable rankMu = 0.0

                for k in 0 .. mu - 1 do
                    let u, _, _, _ = sorted[k]
                    let y = (u[i] - oldMean[i]) / max 1e-9 sigma
                    rankMu <- rankMu + weights[k] * y * y

                diagC[i] <-
                    max
                        1e-4
                        ((1.0 - c1 - cmu) * diagC[i]
                         + c1 * (pc[i] * pc[i] + (1.0 - hsig) * cc * (2.0 - cc) * diagC[i])
                         + cmu * rankMu)

            sigma <- max 0.01 (min 0.50 (sigma * exp ((cs / damps) * (sqrt psNormSq / chiN - 1.0))))

            let _, _, topRaw, topTrain = sorted[0]

            let valEval =
                match applyVector baseCfg specs topRaw with
                | Ok candCfg ->
                    let ve = evalFn candCfg valSeed matchesPerEval

                    if ve.Fitness > bestValFitness then
                        bestValFitness <- ve.Fitness
                        bestVec <- Array.copy topRaw
                        bestCfg <- candCfg

                    ve
                | Error _ ->
                    { Fitness = -1e6
                      CollectiveScore = 0.0
                      ValidatorError = 1e3
                      ExtraInfo = "invalid" }

            printfn
                "  gen %2d/%d  train=%.2f  val=%.2f (best=%.2f)  sigma=%.3f  [%s]"
                gen
                gens
                topTrain.Fitness
                valEval.Fitness
                bestValFitness
                sigma
                valEval.ExtraInfo

            File.AppendAllText(
                historyPath,
                sprintf
                    "%d,%.4f,%.4f,%.2f,%.4f,\"%s\"\n"
                    gen
                    topTrain.Fitness
                    valEval.Fitness
                    valEval.CollectiveScore
                    valEval.ValidatorError
                    valEval.ExtraInfo
            )

        let finalCfg =
            if refitBeliefs then
                printfn "Refitting beliefs on winning config..."
                BeliefFit.run bestCfg 12 3 seedBase
                bestCfg
            else
                bestCfg

        let heldEval = evalFn finalCfg heldoutSeed (max 4 matchesPerEval)

        let overridesLines =
            [ for i in 0 .. dim - 1 ->
                  sprintf "%s=%s" specs[i].Path (bestVec[i].ToString("G6", CultureInfo.InvariantCulture)) ]

        File.WriteAllLines(Path.Combine(outDir, "best-overrides.txt"), overridesLines)

        let summary =
            [ sprintf "preset=%s elapsed=%.1fs" presetName sw.Elapsed.TotalSeconds
              sprintf
                  "baseline_val=%.2f best_val=%.2f heldout=%.2f (%s)"
                  baseVal.Fitness
                  bestValFitness
                  heldEval.Fitness
                  heldEval.ExtraInfo
              "overrides:"
              yield! overridesLines |> List.map (fun l -> "  --set " + l) ]

        File.WriteAllLines(Path.Combine(outDir, "summary.txt"), summary)

        printfn ""
        printfn "Finished in %.1fs | heldout=%.2f (%s)" sw.Elapsed.TotalSeconds heldEval.Fitness heldEval.ExtraInfo
        printfn "Artifacts written to %s" outDir
        0
