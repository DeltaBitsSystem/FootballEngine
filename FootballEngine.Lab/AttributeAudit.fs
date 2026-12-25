namespace FootballEngine.Lab

open System
open FootballEngine
open FootballEngine.Core.Match

/// Evaluates how player attributes affect match outcomes once collective play is fixed:
/// 1) Strength gap battery (85 vs 70, 70 vs 55, 85 vs 55, home & away legs)
/// 2) Single-attribute ablation (one attribute at 85 against 55 between flat-70 sides, measuring dominance ratio)
/// 3) Tier sanity check (flat-62 mid-tier vs flat-75 elite shooting & tempo)
module AttributeAudit =

    type MatchupResult =
        {
            Label: string
            Matches: int
            PointsPerMatch: float
            WinPct: float
            GoalDiffPerMatch: float
            /// One standard error of the goal difference: a smaller value than this says nothing.
            GoalDiffError: float
        }

    type AblationRow =
        { Attribute: string
          PointsDelta: float
          GoalDiffPerMatch: float
          GoalDiffError: float }

    type AuditSummary =
        { Gaps: MatchupResult[]
          Ablations: AblationRow[]
          DominanceRatio: float
          MidTierOnTargetPct: float
          EliteOnTargetPct: float }

    let private playLegs
        (label: string)
        (cfg: BalanceConfig)
        (seedBase: uint64)
        (n: int)
        (transformA: PlayerProfile -> PlayerProfile)
        (transformB: PlayerProfile -> PlayerProfile)
        : MatchupResult =
        let seeds = [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]

        let legResults =
            [| for s in seeds do
                   for aIsHome in [| true; false |] -> (s, aIsHome) |]
            |> Array.Parallel.map (fun (seed, aIsHome) ->
                let mirror =
                    CollectiveAudit.mirrorContext 70.0f (SimulatorRunner.corpusContext cfg seed)

                let mapLineup fn (l: Lineup) =
                    { l with
                        Profiles = l.Profiles |> Array.map fn }

                let ctx =
                    if aIsHome then
                        { mirror with
                            HomeLineup = mapLineup transformA mirror.HomeLineup
                            AwayLineup = mapLineup transformB mirror.AwayLineup }
                    else
                        { mirror with
                            HomeLineup = mapLineup transformB mirror.HomeLineup
                            AwayLineup = mapLineup transformA mirror.AwayLineup }

                let legSeed = if aIsHome then seed else seed ^^^ 0x9E3779B97F4A7C15UL
                let outcome = SimulatorRunner.runContext ctx legSeed
                let hs = outcome.Final.State.HomeScore
                let as' = outcome.Final.State.AwayScore
                let gf, ga = if aIsHome then hs, as' else as', hs

                let pts =
                    if gf > ga then 3.0
                    elif gf = ga then 1.0
                    else 0.0

                let win = if gf > ga then 1.0 else 0.0
                struct (pts, win, float (gf - ga)))

        let total = float (max 1 legResults.Length)
        let pts = (legResults |> Array.sumBy (fun struct (p, _, _) -> p)) / total
        let wins = 100.0 * (legResults |> Array.sumBy (fun struct (_, w, _) -> w)) / total
        let gd = (legResults |> Array.sumBy (fun struct (_, _, d) -> d)) / total

        let spread = legResults |> Array.sumBy (fun struct (_, _, d) -> (d - gd) * (d - gd))

        { Label = label
          Matches = legResults.Length
          PointsPerMatch = pts
          WinPct = wins
          GoalDiffPerMatch = gd
          GoalDiffError = sqrt (spread / max 1.0 (total - 1.0) / total) }

    let private flat (skill: float32) (p: PlayerProfile) = CollectiveAudit.flattenProfile skill p

    /// Raised on one side and lowered on the other: twice the signal of a one-sided change for the same matches.
    let private raised = 85.0f
    let private lowered = 55.0f

    let private ablationsList: (string * (PlayerProfile -> float32 -> PlayerProfile)) list =
        // The control: whatever it reads is luck.
        [ "(none)", (fun p _ -> p)
          "Pace", (fun p v -> { p with Pace = v })
          "Vision", (fun p v -> { p with Vision = v })
          "Passing", (fun p v -> { p with Passing = v })
          "DecisionMaking", (fun p v -> { p with DecisionMaking = v })
          "Teamwork", (fun p v -> { p with Teamwork = v })
          "Positioning", (fun p v -> { p with Positioning = v })
          "Anticipation", (fun p v -> { p with Anticipation = v })
          "Dribbling", (fun p v -> { p with Dribbling = v })
          "Finishing", (fun p v -> { p with Finishing = v })
          "Tackling", (fun p v -> { p with Tackling = v })
          "Stamina", (fun p v -> { p with Stamina = v })
          "Composure", (fun p v -> { p with Composure = v })
          "Strength", (fun p v -> { p with Strength = v })
          "Agility", (fun p v -> { p with Agility = v })
          "Marking", (fun p v -> { p with Marking = v })
          "Crossing", (fun p v -> { p with Crossing = v })
          "Heading", (fun p v -> { p with Heading = v })
          "JumpingReach", (fun p v -> { p with JumpingReach = v })
          "LongShots", (fun p v -> { p with LongShots = v })
          "Aggression", (fun p v -> { p with Aggression = v })
          "Flair", (fun p v -> { p with Flair = v })
          "Handling", (fun p v -> { p with Handling = v })
          "AerialReach", (fun p v -> { p with AerialReach = v }) ]

    let measure (cfg: BalanceConfig) (seedBase: uint64) (n: int) : AuditSummary =
        let gaps =
            [| playLegs "85 vs 70" cfg seedBase n (flat 85.0f) (flat 70.0f)
               playLegs "70 vs 55" cfg (seedBase + 101UL) n (flat 70.0f) (flat 55.0f)
               playLegs "85 vs 55" cfg (seedBase + 202UL) n (flat 85.0f) (flat 55.0f) |]

        let ablations =
            ablationsList
            |> List.mapi (fun idx (name, setter) ->
                let res =
                    playLegs name cfg (seedBase + uint64 (300 + idx * 37)) n (fun p -> setter p raised) (fun p ->
                        setter p lowered)

                { Attribute = name
                  PointsDelta = res.PointsPerMatch - 1.5
                  GoalDiffPerMatch = res.GoalDiffPerMatch
                  GoalDiffError = res.GoalDiffError })
            |> Array.ofList

        let absDeltas = ablations |> Array.map (fun r -> abs r.PointsDelta) |> Array.sort
        let medianDelta = absDeltas[absDeltas.Length / 2]
        let maxDelta = absDeltas[absDeltas.Length - 1]
        let dominanceRatio = maxDelta / max 0.05 medianDelta

        let mid = CollectiveAudit.measure true 62.0f cfg (seedBase + 900UL) (max 2 n)
        let elite = CollectiveAudit.measure true 75.0f cfg (seedBase + 950UL) (max 2 n)

        { Gaps = gaps
          Ablations = ablations
          DominanceRatio = dominanceRatio
          MidTierOnTargetPct = mid.OnTargetPct
          EliteOnTargetPct = elite.OnTargetPct }

    let run (cfg: BalanceConfig) (seedBase: uint64) (n: int) : unit =
        let s = measure cfg seedBase n
        printfn "== AttributeAudit (%d seeds x 2 legs = %d matches per row, seedBase=%d) ==" n (n * 2) seedBase
        printfn "Strength gaps:"

        for g in s.Gaps do
            printfn
                "  %-10s  pts/m %.2f  win %5.1f%%  gd %+5.2f ±%.2f"
                g.Label
                g.PointsPerMatch
                g.WinPct
                g.GoalDiffPerMatch
                g.GoalDiffError

        printfn ""
        printfn "One attribute at 85 against 55, everything else level at 70:"

        for a in s.Ablations |> Array.sortByDescending _.PointsDelta do
            printfn
                "  %-15s  ptsDelta %+5.2f  gd %+5.2f ±%.2f"
                a.Attribute
                a.PointsDelta
                a.GoalDiffPerMatch
                a.GoalDiffError

        printfn "  dominance ratio (max/median |ptsDelta|): %.2f (target <= 3.00)" s.DominanceRatio
        printfn ""
        printfn "Tier sanity (mirror flat-62 vs flat-75):"
        printfn "  flat-62 on-target: %.1f%% | flat-75 on-target: %.1f%%" s.MidTierOnTargetPct s.EliteOnTargetPct
