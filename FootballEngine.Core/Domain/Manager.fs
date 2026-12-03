namespace FootballEngine.Domain

open FootballEngine

type SquadNeed =
    | NeedsPosition of Position
    | NeedsDepth of Position
    /// The club's best available player at this position trails its best eleven by more than the market tolerates.
    | NeedsQualityUpgrade of Position

type TransferTarget =
    { PlayerId: PlayerId
      Priority: float
      MaxFee: Money }

/// AI transfer discipline: the bench-warmer invariant and value tolerance.
[<Struct>]
type TransferConfig =
    { BenchWarmerAgeMin: int
      MinMatchesForSquadPlayer: int
      MaxOver25BenchWarmers: int
      OverpayTolerance: decimal }

type ManagerIntent =
    { ClubId: ClubId
      CoachId: StaffId
      Needs: SquadNeed list
      Targets: TransferTarget list
      PlayersToSell: PlayerId list
      BudgetAllocation: Money }

module SquadAnalysis =

    /// Quality needs compare every position the squad covers with the mean of its best eleven: a position whose best
    /// available player trails that mean by more than the tolerance is a weak link worth an upgrade. Reading only the
    /// positions of the best eleven missed exactly the weak link, because a weak striker is never among the eleven best.
    let private qualityNeeds (market: MarketConfig) (squad: Player list) : SquadNeed list =
        let xi = squad |> List.sortByDescending _.CurrentSkill |> List.truncate 11

        match xi with
        | [] -> []
        | _ ->
            let xiMean = xi |> List.averageBy (fun p -> float p.CurrentSkill)

            let available =
                squad
                |> List.filter (fun p ->
                    match p.Status with
                    | Injured _ -> false
                    | _ -> true)

            squad
            |> List.map _.Position
            |> List.distinct
            |> List.choose (fun pos ->
                available
                |> List.filter (fun p -> p.Position = pos)
                |> List.sortByDescending _.CurrentSkill
                |> List.tryHead
                |> Option.map (fun best -> pos, xiMean - float best.CurrentSkill))
            |> List.filter (fun (_, gap) -> gap > float market.QualityGapBelowXi)
            |> List.sortByDescending snd
            |> List.truncate market.MaxQualityNeedsPerWindow
            |> List.map (fun (pos, _) -> NeedsQualityUpgrade pos)

    let assessNeeds (market: MarketConfig) (currentDate: System.DateTime) (squad: Player list) : SquadNeed list =
        let positionCounts =
            squad
            |> List.choose (fun p ->
                match p.Status with
                | Injured _ -> None
                | _ -> Some p.Position)
            |> List.countBy id
            |> Map.ofList

        [ for pos in [ GK; DC; MC; ST; AML; AMR ] do
              let count = positionCounts |> Map.tryFind pos |> Option.defaultValue 0

              if count = 0 then
                  yield NeedsPosition pos
              elif count = 1 then
                  yield NeedsDepth pos
          yield! qualityNeeds market squad ]

    /// The players a club at its ceiling gives up for a quality signing: the weakest of its squad beyond the best
    /// OneInOneOutRank, lowest skill first. A goalkeeper is spared while selling him would leave the club with no more
    /// than MinGoalkeepers keepers, so the cover keeper a club needs is never the price of a signing.
    let makeweights (market: MarketConfig) (count: int) (squad: Player list) : Player list =
        let keepers = squad |> List.filter (fun p -> p.Position = GK) |> List.length

        let beyondStarters =
            squad
            |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> List.skip (min squad.Length market.OneInOneOutRank)
            |> List.sortBy (fun p -> p.CurrentSkill, p.Id)

        let rec pick (remaining: Player list) (keepersLeft: int) (taken: Player list) =
            if taken.Length >= count then
                List.rev taken
            else
                match remaining with
                | [] -> List.rev taken
                | p :: rest when p.Position = GK && keepersLeft - 1 <= market.MinGoalkeepers ->
                    pick rest keepersLeft taken
                | p :: rest ->
                    let keepersAfter = if p.Position = GK then keepersLeft - 1 else keepersLeft
                    pick rest keepersAfter (p :: taken)

        pick beyondStarters keepers []

module TargetSelection =

    /// A positional gap takes the best candidates at the position; a quality need takes only those who beat the
    /// club's current best there by the upgrade gap, since anyone else would not change the XI. `candidatesAt` lists
    /// a position's candidates best first (by skill, ties in a fixed order), so each need reads only its first few.
    let selectTargets
        (market: MarketConfig)
        (squad: Player list)
        (needs: SquadNeed list)
        (candidatesAt: Position -> Player seq)
        : TransferTarget list =
        let target (priority: float) (p: Player) =
            { PlayerId = p.Id
              Priority = priority
              MaxFee = Player.playerValue p.CurrentSkill }

        needs
        |> List.collect (fun need ->
            match need with
            | NeedsQualityUpgrade pos ->
                let bestHere =
                    squad
                    |> List.filter (fun p -> p.Position = pos)
                    |> List.fold (fun best p -> max best p.CurrentSkill) 0

                // Best first, so the first candidate below the gap ends the run.
                candidatesAt pos
                |> Seq.takeWhile (fun p -> p.CurrentSkill >= bestHere + market.QualityUpgradeGap)
                |> Seq.truncate 2
                |> Seq.map (target 1.0)
                |> List.ofSeq
            | NeedsPosition pos -> candidatesAt pos |> Seq.truncate 2 |> Seq.map (target 3.0) |> List.ofSeq
            | NeedsDepth pos -> candidatesAt pos |> Seq.truncate 2 |> Seq.map (target 2.0) |> List.ofSeq)
        |> List.distinctBy (fun t -> t.PlayerId)

    /// A list of candidates as selectTargets reads them: per position, best first, ties in list order.
    let bestFirst (candidates: Player list) : Position -> Player seq =
        fun position ->
            candidates
            |> List.filter (fun p -> p.Position = position)
            |> List.sortByDescending _.CurrentSkill
            |> Seq.ofList
