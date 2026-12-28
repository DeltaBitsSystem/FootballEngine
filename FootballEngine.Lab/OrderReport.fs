namespace FootballEngine.Lab

open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.World

/// What an order or a set-piece routine is worth. The same corpus fixtures are played with one side given the order and
/// again without it, both sides in turn, so what is left is the order.
module OrderReport =

    /// The man an order is about: the opponent's best finisher, or their best passer, both outside the defence.
    type private Aim =
        | Finisher
        | Passer

    /// A set piece still counts as the origin of a goal this long after it is awarded.
    let private setPieceWindow =
        25<subtick> * SimulationClock.defaultClock.SubTicksPerSecond

    type private Row =
        {
            Points: int
            Scored: int
            Conceded: int
            Shots: int
            Touches: int
            /// Mean distance to the nearest outfield opponent while his side has the ball and he does not.
            Space: float
            Carried: int
            Deliveries: int
            DeliveryGoals: int
            DeliveriesFaced: int
            DeliveryGoalsFaced: int
        }

    let private variants: (string * Aim * (PlayerId -> TacticsConfig -> TacticsConfig)) list =
        [ for aim in [ Finisher; Passer ] do
              yield $"nothing, {aim}", aim, (fun _ tactics -> tactics)

              for order in OppositionOrder.all do
                  yield
                      $"{order} {aim}",
                      aim,
                      (fun rival tactics ->
                          { tactics with
                              Opposition = TacticalInstructions.withOrder rival (Some order) [] })
          for routine in AttackingRoutine.all do
              if routine <> AttackingRoutine.Mixed then
                  yield
                      $"attack {routine}",
                      Finisher,
                      (fun _ tactics ->
                          { tactics with
                              SetPieceAttack = routine })
          for routine in DefendingRoutine.all do
              if routine <> DefendingRoutine.Mixed then
                  yield
                      $"defend {routine}",
                      Finisher,
                      (fun _ tactics ->
                          { tactics with
                              SetPieceDefence = routine }) ]

    let private play (cfg: BalanceConfig) seed side aim change =
        let ctx = MatchCorpus.context cfg seed
        let oppSide = MatchWorld.oppOf side

        let rivals =
            (if side = ClubSide.Home then
                 ctx.AwayLineup
             else
                 ctx.HomeLineup)

        let target =
            // The six furthest forward: the deepest five are the keeper and the defence, whatever they are good at.
            let attackers =
                Array.zip rivals.Profiles rivals.BasePositions
                |> Array.truncate rivals.StarterCount
                |> Array.sortByDescending (fun (_, place) -> float place.X)
                |> Array.truncate 6
                |> Array.map fst

            match aim with
            | Finisher -> (attackers |> Array.maxBy _.Finishing).Id
            | Passer -> (attackers |> Array.maxBy _.Passing).Id

        let edit (club: ClubRef) =
            { club with
                BaseTactics = change target club.BaseTactics }

        let ctx =
            if side = ClubSide.Home then
                { ctx with
                    HomeClub = edit ctx.HomeClub }
            else
                { ctx with
                    AwayClub = edit ctx.AwayClub }

        let mutable shots = 0
        let mutable touches = 0
        let mutable carried = 0
        let mutable spaceSum = 0.0
        let mutable spaceCount = 0
        let deliveries = [| 0; 0 |]
        let deliveryGoals = [| 0; 0 |]
        let mutable last = ValueNone

        let observe (world: World) (events: MatchEvent seq) =
            for ev in events do
                match ev.Data with
                | EventData.Shot(shooter = player) when player = target -> shots <- shots + 1
                | EventData.Possession(_, player) when player = target -> touches <- touches + 1
                | EventData.OrderCarriedOut(by, _, _)
                | EventData.RoutineCalled(_, by, _) when by = side -> carried <- carried + 1
                | EventData.RestartPlanned plan ->
                    let crossed = SetPieceLayout.delivered ctx plan.Kind plan.Side plan.Spot

                    last <-
                        if crossed then
                            let i = if plan.Side = side then 0 else 1
                            deliveries[i] <- deliveries[i] + 1
                            ValueSome(struct (i, plan.Side, ev.Tick))
                        else
                            ValueNone
                | EventData.Goal(by, _, _, _) ->
                    match last with
                    | ValueSome(struct (i, taker, since)) when taker = by && ev.Tick - since <= setPieceWindow ->
                        deliveryGoals[i] <- deliveryGoals[i] + 1
                    | _ -> ()
                | _ -> ()

            match world.State.Flow, world.State.Ball.Control with
            | MatchFlow.Live, BallControl.Controlled(owner, holder) when owner = oppSide && holder <> target ->
                let slot = MatchWorld.slotIndex ctx oppSide target
                let own = (MatchWorld.team world side).Frame
                let theirs = (MatchWorld.team world oppSide).Frame

                if slot >= 0 && MatchWorld.isActive theirs slot then
                    let mutable nearest = infinity

                    for man in MatchWorld.activeSlots own do
                        if own.SlotRoles[man] <> SlotRole.Goalkeeper then
                            let dx = float (own.PosX[man] - theirs.PosX[slot])
                            let dy = float (own.PosY[man] - theirs.PosY[slot])
                            nearest <- min nearest (sqrt (dx * dx + dy * dy))

                    spaceSum <- spaceSum + nearest
                    spaceCount <- spaceCount + 1
            | _ -> ()

        let final = MatchCorpus.runObserved ctx seed observe
        let state = final.State

        let scored, conceded =
            if side = ClubSide.Home then
                state.HomeScore, state.AwayScore
            else
                state.AwayScore, state.HomeScore

        { Points =
            if scored > conceded then 3
            elif scored = conceded then 1
            else 0
          Scored = scored
          Conceded = conceded
          Shots = shots
          Touches = touches
          Space = spaceSum / float (max 1 spaceCount)
          Carried = carried
          Deliveries = deliveries[0]
          DeliveryGoals = deliveryGoals[0]
          DeliveriesFaced = deliveries[1]
          DeliveryGoalsFaced = deliveryGoals[1] }

    let run (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let jobs =
            [| for index, (_, aim, change) in List.indexed variants do
                   for seed in MatchCorpus.seeds seedBase n do
                       for side in [ ClubSide.Home; ClubSide.Away ] do
                           yield index, seed, side, aim, change |]

        let rows =
            jobs
            |> Array.Parallel.map (fun (index, seed, side, aim, change) -> index, play cfg seed side aim change)

        printfn "One side given each order against the same side without it (%d seeds, both sides), per match." n
        printfn "Man: the opponent the order is about. Deliveries: corners and crossed free kicks, goals within 25 s."
        printfn ""

        printfn
            "  %-20s points   for  against | man: shots  touches  space m | carried out | own deliveries goals/100 | faced goals/100"
            ""

        for index, (name, _, _) in List.indexed variants do
            let mine = rows |> Array.filter (fst >> (=) index) |> Array.map snd
            let mean pick = mine |> Array.averageBy (pick >> float)

            let per100 goals from =
                100.0 * mean goals / max 1e-9 (mean from)

            printfn
                "  %-20s %6.2f %5.2f %8.2f | %10.2f %8.1f %8.2f | %11.1f | %14.1f %9.1f | %5.1f %9.1f"
                name
                (mean _.Points)
                (mean _.Scored)
                (mean _.Conceded)
                (mean _.Shots)
                (mean _.Touches)
                (mine |> Array.averageBy _.Space)
                (mean _.Carried)
                (mean _.Deliveries)
                (per100 _.DeliveryGoals _.Deliveries)
                (mean _.DeliveriesFaced)
                (per100 _.DeliveryGoalsFaced _.DeliveriesFaced)
