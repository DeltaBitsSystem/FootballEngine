namespace FootballEngine

open System
open FootballEngine.Core.Match.DetMath
open FootballEngine.Domain


module Stats =

    let clamp (lo: int) hi v = Math.Clamp(v, lo, hi)

    let rollProbability () : float = RNG.roll ()

    let normalSample (mean: float) (stdDev: float) : float = Distributions.normal mean stdDev

    let normalInt (mean: float) (stdDev: float) (lo: int) (hi: int) =
        Distributions.normal mean stdDev
        |> Math.Round
        |> int
        |> fun n -> Math.Clamp(n, lo, hi)

    let normalFloat (mean: float) (stdDev: float) (lo: float) (hi: float) =
        Distributions.normal mean stdDev |> fun n -> Math.Clamp(n, lo, hi)

    let betaInt (alpha: float) (beta: float) (lo: int) (hi: int) =
        Distributions.beta alpha beta
        |> fun s -> lo + int (Math.Round(s * float (hi - lo)))
        |> fun n -> Math.Clamp(n, lo, hi)

    let bernoulli (p: float) : bool =
        let clampedP = if Double.IsNaN p then 0.0 else Math.Clamp(p, 0.0, 1.0)
        Distributions.bernoulli clampedP

    let betaSample (mean: float) (concentration: float) : float =
        let clampedMean = Math.Clamp(mean, 0.01, 0.99)
        let alpha = Math.Max(0.01, clampedMean * concentration)
        let betaVal = Math.Max(0.01, (1.0 - clampedMean) * concentration)
        Distributions.beta alpha betaVal

    let pickWeighted (weights: (float * 'a) list) : 'a =
        let total = weights |> List.sumBy fst
        let roll = RNG.uniform 0.0 total

        weights
        |> List.fold
            (fun (acc, chosen) (w, v) ->
                match chosen with
                | Some _ -> acc, chosen
                | None ->
                    let acc' = acc + w
                    if roll <= acc' then acc', Some v else acc', None)
            (0.0, None)
        |> snd
        |> Option.defaultWith (fun () -> weights |> List.last |> snd)
