namespace FootballEngine.Core.Tests.World

open Expecto
open FootballEngine.Core.Match

/// The carrier's beliefs against the engine. A carrier chooses by expected value; when his belief about a shot or a
/// possession drifts from what the strikes, keepers and defenders produce, he chases chances the match never pays and
/// every statistic downstream moves. Physics changes are expected to move outcomes; this suite says which belief has
/// to be refitted (`Training fit-beliefs`) instead of letting the shot count or the score drift silently.
module BeliefCalibrationTests =

    /// Held out from the fit, which plays the corpus from seed 42.
    let private seedBase = 4660UL
    /// Enough decided shots that a shot belief off by a factor of two sits beyond the tolerance (24 matches left
    /// a halved belief at 3.7 standard errors; with carriers shooting less, 40 left it at 3.6).
    let private matches = 60

    /// A band is judged when it holds enough samples for its rate to mean something.
    let private minimumCount = 150

    /// Standard errors a band may sit from its belief. Samples of one possession share an outcome across the bands it
    /// crosses, and the corpus is small, so the bound is wider than a textbook three.
    let private tolerance = 4.0

    let private played =
        lazy (MatchCorpus.beliefSamples BalanceConfig.defaultConfig seedBase matches)

    let private samples =
        lazy
            (let played = played.Value

             played |> Array.collect (fun (r, _) -> r.Possessions.ToArray()),
             played |> Array.collect (fun (r, _) -> r.Shots.ToArray()),
             played |> Array.collect (fun (r, _) -> r.Passes.ToArray()))

    let private actions =
        lazy
            (let played = played.Value

             played |> Array.collect (fun (r, _) -> r.Carries.ToArray()),
             played |> Array.collect (fun (r, _) -> r.Holds.ToArray()),
             played |> Array.collect (fun (r, _) -> r.Crosses.ToArray()))

    /// A carrier re-decides about ten times a second, so his carry and hold samples come in long runs that share
    /// what happened; standard errors over them would call a belief off by a hair a failure. These beliefs are judged
    /// by ratio instead: where a band of believed loss holds at least `minimumLosses` losses, the realised loss must
    /// be within `lossRatio` of the belief either way.
    let private minimumLosses = 30
    let private lossRatio = 1.5

    let private lossEdges =
        [| 0.0; 0.002; 0.005; 0.01; 0.02; 0.05; 0.1; 0.2; 0.3; 0.5; 1.01 |]

    /// The bands of believed loss, with at least `minimumLosses` losses, whose realised loss is off by more than
    /// `lossRatio`.
    let private offLoss (believed: float[]) (lost: bool[]) =
        let bands = BeliefAudit.reliability lossEdges believed lost

        let judged =
            bands
            |> Array.filter (fun b -> b.Realised * float b.Count >= float minimumLosses)

        judged,
        judged
        |> Array.filter (fun b -> b.Realised > lossRatio * b.Believed || b.Realised * lossRatio < b.Believed)

    let private shown (bands: BeliefAudit.BandCheck[]) =
        bands
        |> Array.map (fun b -> sprintf "believed %.6f realised %.6f n=%d" b.Believed b.Realised b.Count)
        |> String.concat "; "

    let private offBands (bands: BeliefAudit.BandCheck[]) =
        bands |> Array.filter (fun b -> b.Count >= minimumCount && abs b.Z > tolerance)

    /// The claim with the bands that break it, so a failure says which belief is off and by how much.
    let private told (claim: string) (bands: BeliefAudit.BandCheck[]) =
        offBands bands
        |> Array.map (fun b -> sprintf "believed %.4f realised %.4f n=%d z=%.1f" b.Believed b.Realised b.Count b.Z)
        |> String.concat "; "
        |> sprintf "%s: %s" claim

    /// Goals the decided shots scored against the chance the shooters believed they had, in standard errors of the
    /// believed total.
    let private shotZ (shots: BeliefAudit.ShotSample[]) (believe: BeliefAudit.ShotSample -> float) =
        let believed = shots |> Array.sumBy believe

        let spread =
            sqrt (shots |> Array.sumBy (fun s -> let p = believe s in p * (1.0 - p)))

        let scored =
            shots
            |> Array.filter (fun s -> s.Result = ShotResult.OnTarget false)
            |> Array.length

        (float scored - believed) / max 1e-9 spread

    let private threatTimes (k: float) (s: BeliefAudit.PossessionSample) : BeliefAudit.PossessionSample =
        { s with Believed = k * s.Believed }

    /// Bands of believed pass completion, from risky passes to the safest. The fitted belief is narrow (the race
    /// margin moves it between a floor and a ceiling close together), so the bands are fine where it lives.
    let private passEdges =
        [| 0.0; 0.6; 0.7; 0.8; 0.85; 0.9; 0.92; 0.93; 0.94; 0.96; 1.01 |]

    let private failureTimes (k: float) (s: BeliefAudit.PassSample) : BeliefAudit.PassSample =
        { s with
            Believed = 1.0 - min 1.0 (k * (1.0 - s.Believed)) }

    let private carryLoss (k: float) (carries: BeliefAudit.CarrySample[]) =
        carries |> Array.map (fun c -> min 1.0 (k * (1.0 - c.Believed))), carries |> Array.map (fun c -> not c.Kept)

    let private holdLoss (k: float) (holds: BeliefAudit.HoldSample[]) =
        holds |> Array.map (fun h -> min 1.0 (k * h.Believed)), holds |> Array.map _.Lost

    /// Crosses a team-mate met against the believed total, in standard errors of it.
    let private crossZ (crosses: BeliefAudit.CrossSample[]) (k: float) =
        let believed = crosses |> Array.map (fun c -> min 1.0 (k * c.Believed))
        let spread = sqrt (believed |> Array.sumBy (fun p -> p * (1.0 - p)))
        let met = crosses |> Array.filter _.Met |> Array.length
        (float met - Array.sum believed) / max 1e-9 spread

    /// Standard errors between missed crosses the attack kept and the believed retention, scaled by `k`.
    let private retentionZ (missed: BeliefAudit.CrossSample[]) (k: float) =
        let p = min 1.0 (k * BalanceConfig.defaultConfig.ExpectedValue.CrossRetention)
        let n = float missed.Length
        let kept = missed |> Array.filter _.Retained |> Array.length
        (float kept - n * p) / max 1e-9 (sqrt (n * p * (1.0 - p)))

    let tests =
        testList
            "BeliefCalibration"
            [ testCase "possession value matches how often possessions end in goals, band by band" (fun _ ->
                  let possessions, _, _ = samples.Value
                  let bands = BeliefAudit.possessionBands possessions

                  Expect.isGreaterThan
                      (bands |> Array.filter (fun b -> b.Count >= minimumCount) |> Array.length)
                      4
                      "most bands are populated enough to judge"

                  Expect.isEmpty (offBands bands) (told "every populated band is within tolerance of its belief" bands))

              testCase "the shots a carrier decides on score as often as he believes" (fun _ ->
                  let _, shots, _ = samples.Value
                  Expect.isGreaterThan shots.Length 200 "enough decided shots to judge"
                  let z = shotZ shots _.Believed

                  Expect.isLessThan
                      (abs z)
                      tolerance
                      $"goals from decided shots are {z:F2} standard errors from the belief")

              testCase "passes arrive as often as the passer believes, from risky to safe" (fun _ ->
                  let _, _, passes = samples.Value
                  let bands = BeliefAudit.passBands passEdges passes

                  Expect.isGreaterThan
                      (bands |> Array.filter (fun b -> b.Count >= minimumCount) |> Array.length)
                      1
                      "risky and safe passes are both populated enough to judge"

                  Expect.isEmpty (offBands bands) (told "every populated band is within tolerance of its belief" bands))

              testCase "carries keep the ball as often as the carrier believes" (fun _ ->
                  let carries, _, _ = actions.Value
                  let judged, off = carries |> carryLoss 1.0 ||> offLoss
                  Expect.isGreaterThan judged.Length 1 "several bands of carry risk hold enough losses to judge"

                  Expect.isEmpty
                      off
                      $"carry loss is within {lossRatio}x of the belief in every judged band: {shown off}")

              testCase "a ball taken is lost before the next touch as often as believed" (fun _ ->
                  let _, holds, _ = actions.Value
                  let judged, off = holds |> holdLoss 1.0 ||> offLoss
                  Expect.isGreaterThan judged.Length 1 "several bands of hold risk hold enough losses to judge"

                  Expect.isEmpty
                      off
                      $"hold loss is within {lossRatio}x of the belief in every judged band: {shown off}")

              testCase "crosses find a team-mate as often as the crosser believes" (fun _ ->
                  let _, _, crosses = actions.Value
                  Expect.isGreaterThan crosses.Length 100 "enough crosses to judge"
                  let z = crossZ crosses 1.0
                  Expect.isLessThan (abs z) tolerance $"met crosses are {z:F2} standard errors from the belief")

              testCase "a missed cross is kept by the attack as often as the crosser believes" (fun _ ->
                  let _, _, crosses = actions.Value
                  let missed = crosses |> Array.filter (fun c -> not c.Met)
                  Expect.isGreaterThan missed.Length 100 "enough missed crosses to judge"
                  let z = retentionZ missed 1.0

                  Expect.isLessThan (abs z) tolerance $"kept missed crosses are {z:F2} standard errors from the belief")

              testCase "a belief twice too high or too low is caught" (fun _ ->
                  let possessions, shots, passes = samples.Value

                  for k in [ 0.5; 2.0 ] do
                      let bands = BeliefAudit.possessionBands (possessions |> Array.map (threatTimes k))

                      Expect.isNonEmpty (offBands bands) $"possession value scaled by {k} is flagged"
                      let z = shotZ shots (fun s -> k * s.Believed)
                      Expect.isGreaterThan (abs z) tolerance $"shot chance scaled by {k} is flagged"

                      let passBands =
                          BeliefAudit.passBands passEdges (passes |> Array.map (failureTimes k))

                      Expect.isNonEmpty (offBands passBands) $"pass failure chance scaled by {k} is flagged"

                      let carries, holds, crosses = actions.Value
                      let _, carryOff = carries |> carryLoss k ||> offLoss
                      Expect.isNonEmpty carryOff $"carry loss scaled by {k} is flagged"
                      let _, holdOff = holds |> holdLoss k ||> offLoss
                      Expect.isNonEmpty holdOff $"hold loss scaled by {k} is flagged"
                      Expect.isGreaterThan (abs (crossZ crosses k)) tolerance $"cross chance scaled by {k} is flagged"

                      let missed = crosses |> Array.filter (fun c -> not c.Met)

                      Expect.isGreaterThan
                          (abs (retentionZ missed k))
                          tolerance
                          $"cross retention scaled by {k} is flagged") ]
