namespace FootballEngine.Domain

type SquadNeed =
    | NeedsPosition of Position
    | NeedsDepth of Position
    /// The club's best available player at this position trails its best eleven by more than the market tolerates.
    | NeedsQualityUpgrade of Position

type TransferTarget =
    { PlayerId: PlayerId
      Priority: float
      MaxFee: decimal }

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
      BudgetAllocation: decimal }

module SquadAnalysis =

    /// Quality needs are read off the club's best eleven: each position they use is judged by its best available
    /// player, and a position that trails the XI mean by more than the tolerance is a weak link worth an upgrade.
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

            xi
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

module TargetSelection =

    /// A positional gap takes the best candidates at the position; a quality need takes only those who beat the
    /// club's current best there by the upgrade gap, since anyone else would not change the XI.
    let selectTargets
        (market: MarketConfig)
        (squad: Player list)
        (needs: SquadNeed list)
        (candidates: Player list)
        : TransferTarget list =
        let target (priority: float) (p: Player) =
            { PlayerId = p.Id
              Priority = priority
              MaxFee = Player.playerValue p.CurrentSkill |> decimal }

        needs
        |> List.collect (fun need ->
            match need with
            | NeedsQualityUpgrade pos ->
                let bestHere =
                    squad
                    |> List.filter (fun p -> p.Position = pos)
                    |> List.fold (fun best p -> max best p.CurrentSkill) 0

                candidates
                |> List.filter (fun p -> p.Position = pos && p.CurrentSkill >= bestHere + market.QualityUpgradeGap)
                |> List.sortByDescending _.CurrentSkill
                |> List.truncate 2
                |> List.map (target 1.0)
            | NeedsPosition pos ->
                candidates
                |> List.filter (fun p -> p.Position = pos)
                |> List.sortByDescending _.CurrentSkill
                |> List.truncate 2
                |> List.map (target 3.0)
            | NeedsDepth pos ->
                candidates
                |> List.filter (fun p -> p.Position = pos)
                |> List.sortByDescending _.CurrentSkill
                |> List.truncate 2
                |> List.map (target 2.0))
        |> List.distinctBy (fun t -> t.PlayerId)
