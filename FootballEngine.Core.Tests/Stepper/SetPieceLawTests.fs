namespace FootballEngine.Core.Tests.Stepper

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// The Laws a restart must satisfy, one rule per case, each with a negative control: a plan the rule must reject.
/// The planner's own output is checked for every kind, so a layout change cannot quietly break a law.
module SetPieceLawTests =

    let private sctx ctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private withReferee (change: RefereeConfig -> RefereeConfig) (ctx: MatchContext) : MatchContext =
        { ctx with
            Config =
                { ctx.Config with
                    Referee = change ctx.Config.Referee } }

    /// Everyone stands well away from the spot, so only the planned targets decide the geometry. The executor
    /// stands on the spot: the kick is taken from there.
    let private arrange (world: World) (executorSide: ClubSide) (executorSlot: int) (spot: Vec2) : unit =
        for side in [ ClubSide.Home; ClubSide.Away ] do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                let x =
                    if side = ClubSide.Home then
                        -40.0 + float slot
                    else
                        40.0 - float slot

                frame.PosX[slot] <- float32 x
                frame.PosY[slot] <- float32 ((float slot - 5.0) * 3.0)

        let frame = (MatchWorld.team world executorSide).Frame
        frame.PosX[executorSlot] <- float32 spot.X
        frame.PosY[executorSlot] <- float32 spot.Y

    let private planAt
        (ctx: MatchContext)
        (kind: SetPieceKind)
        (side: ClubSide)
        (x: float)
        (y: float)
        (executorSlot: int)
        : World * RestartPlan =
        let world = TestBuilders.minimalWorld ()
        let spot = MatchMath.restartSpot kind side (x * 1.0<meter>) (y * 1.0<meter>)
        let spotVec = Vec2.create (fst spot) (snd spot)

        let planWithExecutor () =
            RestartPlanner.plan
                ctx
                world
                (RestartId 1UL)
                (RestartCause.Foul(None, None))
                kind
                side
                (x * 1.0<meter>)
                (y * 1.0<meter>)
                0<subtick>
            |> Result.defaultWith (fun error -> failtestf "%A planning failed: %A" kind error)

        // The taker is the planner's designated one, not whichever slot the caller names: the harness plants that
        // player on the spot, then plans again so the plan is the one a real restart would publish.
        arrange world side executorSlot spotVec
        let designated = planWithExecutor ()

        let designatedSlot =
            MatchWorld.slotOf ctx side designated.Executor
            |> ValueOption.defaultValue executorSlot

        arrange world side designatedSlot spotVec
        let plan = planWithExecutor ()

        // A run-up taker stands at his mark until the controller walks him to the ball, so the harness puts him there.
        if RestartPlanner.needsRunUp ctx plan then
            let mark = plan.Targets |> Array.find (fun t -> t.Player = plan.Executor)
            let frame = (MatchWorld.team world side).Frame

            let slot =
                MatchWorld.slotOf ctx side plan.Executor
                |> ValueOption.defaultValue designatedSlot

            frame.PosX[slot] <- float32 mark.Position.X
            frame.PosY[slot] <- float32 mark.Position.Y

        world, plan

    let private violationsOf (rule: RestartRules.Rule) (ctx: MatchContext) (world: World) (plan: RestartPlan) =
        (RestartRules.validate ctx world plan).Violations
        |> List.filter (fun violation -> violation.Rule = rule)

    let private withTarget (plan: RestartPlan) (player: PlayerId) (position: Vec2) : RestartPlan =
        { plan with
            Targets =
                plan.Targets
                |> Array.map (fun target ->
                    if target.Player = player then
                        { target with Position = position }
                    else
                        target) }

    let private firstTarget (plan: RestartPlan) (pred: RestartTarget -> bool) : RestartTarget =
        plan.Targets |> Array.find pred

    let private expectRule (_rule: RestartRules.Rule) (violations: RestartRules.Violation list) (message: string) =
        Expect.isNonEmpty violations (sprintf "%s: the rule must reject this plan" message)

    let private expectNoRule (_rule: RestartRules.Rule) (violations: RestartRules.Violation list) (message: string) =
        Expect.isEmpty violations (sprintf "%s: the planner's layout must satisfy the rule" message)

    let private home = ClubSide.Home
    let private away = ClubSide.Away

    let lawTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLawTests"
            [ testCase "kick-off: the planner keeps both teams in their own half" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.KickOff home 0.0 0.0 3

                  expectNoRule
                      RestartRules.Rule.KickoffHalf
                      (violationsOf RestartRules.Rule.KickoffHalf ctx world plan)
                      "kick-off"

                  let ownPlayer =
                      firstTarget plan (fun t -> t.Side = home && t.Role <> RestartRole.Executor)

                  let illegal = withTarget plan ownPlayer.Player (Vec2.create 10.0<meter> 0.0<meter>)

                  expectRule
                      RestartRules.Rule.KickoffHalf
                      (violationsOf RestartRules.Rule.KickoffHalf ctx world illegal)
                      "a home player over the halfway line")

              testCase "kick-off: an opponent in the other half is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.KickOff home 0.0 0.0 3

                  let opponent =
                      firstTarget plan (fun t -> t.Side = away && t.Role <> RestartRole.Executor)

                  // Home defends -X, so Home's half is X <= 0: an Away player at X = -15 stands in Home's half.
                  let illegal = withTarget plan opponent.Player (Vec2.create -15.0<meter> 0.0<meter>)

                  expectRule
                      RestartRules.Rule.KickoffHalf
                      (violationsOf RestartRules.Rule.KickoffHalf ctx world illegal)
                      "an away player standing in Home's half")

              testCase "penalty: the planner keeps everyone outside the area and behind the ball" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.Penalty home 41.5 0.0 3

                  for rule in
                      [ RestartRules.Rule.PenaltyArea
                        RestartRules.Rule.PenaltyRange
                        RestartRules.Rule.PenaltyBehindBall ] do
                      expectNoRule rule (violationsOf rule ctx world plan) (sprintf "%A" rule))

              testCase "penalty: a defender inside the area is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.Penalty home 41.5 0.0 3

                  let defender =
                      firstTarget plan (fun t -> t.Side = away && t.Role = RestartRole.Support)

                  let illegal = withTarget plan defender.Player (Vec2.create 40.0<meter> 0.0<meter>)

                  expectRule
                      RestartRules.Rule.PenaltyArea
                      (violationsOf RestartRules.Rule.PenaltyArea ctx world illegal)
                      "a point inside the box")

              testCase "penalty: a player inside 9.15 m of the spot is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.Penalty home 41.5 0.0 3

                  let defender =
                      firstTarget plan (fun t -> t.Side = away && t.Role = RestartRole.Support)
                  // Outside the box (X < 36) but 8 m from the spot: inside the 9.15 m less the target tolerance.
                  let illegal = withTarget plan defender.Player (Vec2.create 33.5<meter> 0.0<meter>)

                  expectRule
                      RestartRules.Rule.PenaltyRange
                      (violationsOf RestartRules.Rule.PenaltyRange ctx world illegal)
                      "a point 8 m from the spot")

              testCase "penalty: a player nearer the goal line than the ball is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.Penalty home 41.5 0.0 3

                  let defender =
                      firstTarget plan (fun t -> t.Side = away && t.Role = RestartRole.Support)
                  // Outside the box (|Y| > 20.16) and clear of the spot, but in front of the ball.
                  let illegal = withTarget plan defender.Player (Vec2.create 45.0<meter> 25.0<meter>)

                  expectRule
                      RestartRules.Rule.PenaltyBehindBall
                      (violationsOf RestartRules.Rule.PenaltyBehindBall ctx world illegal)
                      "a point in front of the ball line")

              testCase "dropped ball: the planner keeps every other player at the drop distance" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.DroppedBall home 20.0 10.0 3

                  expectNoRule
                      RestartRules.Rule.DroppedBallDistance
                      (violationsOf RestartRules.Rule.DroppedBallDistance ctx world plan)
                      "dropped ball"

                  let other = firstTarget plan (fun t -> t.Player <> plan.Executor && t.Side = away)

                  let illegal =
                      withTarget plan other.Player (Vec2.create (plan.Spot.X + 2.0<meter>) plan.Spot.Y)

                  expectRule
                      RestartRules.Rule.DroppedBallDistance
                      (violationsOf RestartRules.Rule.DroppedBallDistance ctx world illegal)
                      "an opponent 2 m from the drop")

              testCase "goal kick: opponents stay out of the kicking team's penalty area" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let spotX = float (MatchMath.ownGoalX home) + float Pitch.GoalAreaDepth
                  let world, plan = planAt ctx SetPieceKind.GoalKick home spotX 0.0 0

                  expectNoRule
                      RestartRules.Rule.GoalKickArea
                      (violationsOf RestartRules.Rule.GoalKickArea ctx world plan)
                      "goal kick"

                  let opponent =
                      firstTarget plan (fun t -> t.Side = away && t.Role = RestartRole.Support)

                  let illegal = withTarget plan opponent.Player (Vec2.create -40.0<meter> 0.0<meter>)

                  expectRule
                      RestartRules.Rule.GoalKickArea
                      (violationsOf RestartRules.Rule.GoalKickArea ctx world illegal)
                      "an opponent inside the area the ball is kicked from")

              testCase "indirect free kick: never a shot at goal, even from within shooting range" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let _, plan = planAt ctx SetPieceKind.IndirectFreeKick home 30.0 0.0 3

                  match plan.Action with
                  | RestartAction.RestartShot _ -> failtest "an indirect free kick cannot be shot at goal directly"
                  | _ -> ()

                  match
                      RestartPlanner.plan
                          ctx
                          (TestBuilders.minimalWorld ())
                          (RestartId 2UL)
                          (RestartCause.Foul(None, None))
                          SetPieceKind.FreeKick
                          home
                          30.0<meter>
                          0.0<meter>
                          0<subtick>
                  with
                  | Ok freeKick ->
                      match freeKick.Action with
                      | RestartAction.RestartShot _ -> ()
                      | other -> failtestf "control: a free kick in range should shoot, got %A" other
                  | Error error -> failtestf "control planning failed: %A" error)

              testCase "indirect free kick: the wall stands 9.15 m out like a free kick" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world, plan = planAt ctx SetPieceKind.IndirectFreeKick home 30.0 0.0 3

                  expectNoRule
                      RestartRules.Rule.OpponentDistance
                      (violationsOf RestartRules.Rule.OpponentDistance ctx world plan)
                      "indirect free kick wall"

                  let wall = firstTarget plan (fun t -> t.Side = away && t.Role = RestartRole.Wall)

                  let illegal =
                      withTarget plan wall.Player (Vec2.create (plan.Spot.X + 5.0<meter>) plan.Spot.Y)

                  expectRule
                      RestartRules.Rule.OpponentDistance
                      (violationsOf RestartRules.Rule.OpponentDistance ctx world illegal)
                      "a wall player 5 m from the ball")

              testCase "the planner's layouts for every kind satisfy every rule" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  let cases =
                      [ SetPieceKind.KickOff, home, 0.0, 0.0, 3
                        SetPieceKind.ThrowIn, home, 20.0, 33.7, 3
                        SetPieceKind.Corner, home, 52.5, 34.0, 3
                        SetPieceKind.FreeKick, home, 30.0, 0.0, 3
                        SetPieceKind.IndirectFreeKick, home, 30.0, 0.0, 3
                        SetPieceKind.Penalty, home, 41.5, 0.0, 3
                        SetPieceKind.DroppedBall, home, 20.0, 10.0, 3
                        SetPieceKind.GoalKick, home, -47.0, 0.0, 0
                        // A free kick from wide is crossed and one from the own half is played short.
                        SetPieceKind.FreeKick, home, 30.0, 28.0, 3
                        SetPieceKind.FreeKick, home, -10.0, 0.0, 3 ]

                  // Read from the union, so a new restart kind or free-kick play fails here until it has a case.
                  let kinds =
                      Microsoft.FSharp.Reflection.FSharpType.GetUnionCases typeof<SetPieceKind>
                      |> Array.map (fun case -> case.Name)
                      |> Set.ofArray

                  Expect.equal
                      (cases |> List.map (fun (kind, _, _, _, _) -> (sprintf "%A" kind)) |> Set.ofList)
                      kinds
                      "every restart kind has a planned layout here"

                  let plays =
                      cases
                      |> List.filter (fun (kind, _, _, _, _) -> kind = SetPieceKind.FreeKick)
                      |> List.map (fun (kind, side, x, y, _) ->
                          let spot = MatchMath.restartSpot kind side (x * 1.0<meter>) (y * 1.0<meter>)

                          SetPieceTakers.freeKickPlay
                              ctx
                              FootballEngine.Domain.AttackingRoutine.Mixed
                              side
                              kind
                              (Vec2.create (fst spot) (snd spot)))
                      |> Set.ofList

                  Expect.equal
                      plays
                      (set
                          [ SetPieceTakers.FreeKickPlay.Direct
                            SetPieceTakers.FreeKickPlay.Crossed
                            SetPieceTakers.FreeKickPlay.Short ])
                      "every free-kick play is planned here"

                  for kind, side, x, y, slot in cases do
                      let world, plan = planAt ctx kind side x y slot
                      let validation = RestartRules.validate ctx world plan

                      Expect.isTrue
                          validation.Valid
                          (sprintf "%A: %A" kind (validation.Violations |> List.map (fun v -> v.Rule, v.Detail))))

              testCase "offside restarts as an indirect free kick for the defending side" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let attacker = ctx.HomeLineup.Profiles.[9].Id

                  EventApply.apply
                      ctx
                      world
                      { Tick = 0<subtick>
                        Data = EventData.Offside attacker }

                  match world.State.Flow with
                  | MatchFlow.Restart restart ->
                      Expect.equal restart.Kind SetPieceKind.IndirectFreeKick "offside is an indirect free kick"
                      Expect.equal restart.Side away "the defending side takes it"
                  | flow -> failtestf "expected a restart after offside, got %A" flow)

              testCase "a dropped ball restarts where the ball stood, not as a free kick" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()

                  EventApply.apply
                      ctx
                      world
                      { Tick = 0<subtick>
                        Data = EventData.SetPieceAt(SetPieceKind.DroppedBall, home, 12.0<meter>, -6.0<meter>) }

                  match world.State.Flow with
                  | MatchFlow.Restart restart ->
                      Expect.equal restart.Kind SetPieceKind.DroppedBall "the kind is a dropped ball"
                      Expect.equal restart.Cause RestartCause.InjuryStoppage "the cause is the stoppage"
                      Expect.equal restart.Spot.X 12.0<meter> "the drop stays where it was"
                      Expect.equal restart.Spot.Y -6.0<meter> "the drop stays where it was"
                  | flow -> failtestf "expected a dropped ball restart, got %A" flow)

              // Box contact: a referee who gives every box contact (chance 1) must still stop play for the appeal.
              testCase "a waved-away minor box foul emits PenaltyAppealDenied and no restart" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withReferee (fun r -> { r with BoxContactAwardChance = 0.0 })

                  let world = TestBuilders.minimalWorld ()
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id
                  let buf = buffer ()

                  buf.Applied.Add
                      { Tick = 0<subtick>
                        Data =
                          EventData.Foul(
                              fouler,
                              fouled,
                              FoulSeverity.Minor,
                              CardDecision.NoCard,
                              (-42.5<meter>, 0.0<meter>)
                          ) }

                  RefereeFouls.step (sctx ctx) (Rng.ofSeed 42UL) world buf |> ignore

                  Expect.exists
                      buf.Events
                      (fun ev ->
                          match ev.Data with
                          | EventData.PenaltyAppealDenied(f, d) -> f = fouler && d = fouled
                          | _ -> false)
                      "the appeal is denied"

                  Expect.isFalse
                      (buf.Events
                       |> Seq.exists (fun ev ->
                           match ev.Data with
                           | EventData.SetPieceAt _ -> true
                           | _ -> false))
                      "no restart follows a denied appeal")

              testCase "a denied appeal draws no card, while the same contact drawn as a penalty does" (fun _ ->
                  let cardsFor (chance: float) =
                      let ctx =
                          TestBuilders.defaultCtx ()
                          |> withReferee (fun r ->
                              { r with
                                  BoxContactAwardChance = chance
                                  FoulTacticalChance = 1.0 })

                      let world = TestBuilders.minimalWorld ()
                      let fouler = ctx.HomeLineup.Profiles.[5].Id
                      let fouled = ctx.AwayLineup.Profiles.[6].Id
                      let buf = buffer ()

                      buf.Applied.Add
                          { Tick = 0<subtick>
                            Data =
                              EventData.Foul(
                                  fouler,
                                  fouled,
                                  FoulSeverity.Tactical,
                                  CardDecision.NoCard,
                                  (-42.5<meter>, 0.0<meter>)
                              ) }

                      RefereeFouls.step (sctx ctx) (Rng.ofSeed 42UL) world buf |> ignore

                      buf.Events
                      |> Seq.filter (fun ev ->
                          match ev.Data with
                          | EventData.Card _ -> true
                          | _ -> false)
                      |> Seq.length

                  // Control: with the tactical sanction certain, the card only appears when the appeal is not denied.
                  Expect.equal (cardsFor 0.0) 0 "a waved-away appeal is no offence to book"
                  Expect.equal (cardsFor 1.0) 1 "the control: the same contact given as a penalty is booked")

              testCase "a yellow-worthy box foul is always a penalty" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withReferee (fun r -> { r with BoxContactAwardChance = 0.0 })

                  let world = TestBuilders.minimalWorld ()
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id
                  let buf = buffer ()

                  buf.Applied.Add
                      { Tick = 0<subtick>
                        Data =
                          EventData.Foul(
                              fouler,
                              fouled,
                              FoulSeverity.YellowWorthy,
                              CardDecision.NoCard,
                              (-42.5<meter>, 0.0<meter>)
                          ) }

                  RefereeFouls.step (sctx ctx) (Rng.ofSeed 42UL) world buf |> ignore

                  Expect.exists
                      buf.Events
                      (fun ev ->
                          match ev.Data with
                          | EventData.SetPieceAt(SetPieceKind.Penalty, ClubSide.Away, _, _) -> true
                          | _ -> false)
                      "a reckless box foul is a penalty even when minor contact is waved away")

              testCase "a tactical box foul is a penalty when the referee gives every box contact" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withReferee (fun r -> { r with BoxContactAwardChance = 1.0 })

                  let world = TestBuilders.minimalWorld ()
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id
                  let buf = buffer ()

                  buf.Applied.Add
                      { Tick = 0<subtick>
                        Data =
                          EventData.Foul(
                              fouler,
                              fouled,
                              FoulSeverity.Tactical,
                              CardDecision.NoCard,
                              (-42.5<meter>, 0.0<meter>)
                          ) }

                  RefereeFouls.step (sctx ctx) (Rng.ofSeed 42UL) world buf |> ignore

                  Expect.exists
                      buf.Events
                      (fun ev ->
                          match ev.Data with
                          | EventData.SetPieceAt(SetPieceKind.Penalty, ClubSide.Away, _, _) -> true
                          | _ -> false)
                      "chance 1 awards the penalty")

              testCase
                  "a goal straight from an indirect free kick is not a goal: the defence takes a goal kick"
                  (fun _ ->
                      let ctx = TestBuilders.defaultCtx ()
                      let world = TestBuilders.minimalWorld ()
                      let shooter = ctx.HomeLineup.Profiles.[9].Id

                      let impulse =
                          BallPhysics.createImpulse
                              shooter
                              { X = Pitch.awayGoalX - 0.5<meter>
                                Y = 0.5<meter>
                                Z = 0.0<meter> }
                              { X = 20.0<meterPerSecond>
                                Y = 0.0<meterPerSecond>
                                Z = 0.0<meterPerSecond> }
                              { Top = 0.0<radianPerSecond>
                                Side = 0.0<radianPerSecond>
                                Roll = 0.0<radianPerSecond> }
                              None
                              (StrikeKind.Restart SetPieceKind.IndirectFreeKick)
                              (SimTick.ofSubTicks 0<subtick>)
                              (ExecutionContext.SetPiece SetPieceKind.IndirectFreeKick)

                      BallPhysics.applyImpulse
                          world
                          impulse
                          (TrajectoryIntent.Struck(
                              shooter,
                              20.0<meterPerSecond>,
                              Vec2.create 0.0<meter> 0.0<meter>,
                              0.5
                          ))
                          (Some 0<subtick>)

                      world.State <-
                          { world.State with
                              Ball =
                                  { world.State.Ball with
                                      Position =
                                          { X = Pitch.awayGoalX + 0.2<meter>
                                            Y = 0.5<meter>
                                            Z = 0.0<meter>
                                            Vx = 20.0<meterPerSecond>
                                            Vy = 0.0<meterPerSecond>
                                            Vz = 0.0<meterPerSecond> }
                                      ArrivalGate = Some 0<subtick>
                                      Trajectory =
                                          Some(
                                              TrajectoryIntent.Struck(
                                                  shooter,
                                                  20.0<meterPerSecond>,
                                                  Vec2.create 0.0<meter> 0.0<meter>,
                                                  0.5
                                              )
                                          ) } }

                      let buf = buffer ()
                      BallOutcome.step (sctx ctx) (Rng.ofSeed 5UL) world buf |> ignore

                      Expect.isFalse
                          (buf.Events
                           |> Seq.exists (fun ev ->
                               match ev.Data with
                               | EventData.Goal _ -> true
                               | _ -> false))
                          "no goal is given directly from the indirect free kick"

                      Expect.exists
                          buf.Events
                          (fun ev ->
                              match ev.Data with
                              | EventData.SetPiece(SetPieceKind.GoalKick, ClubSide.Away) -> true
                              | _ -> false)
                          "the defending side restarts with a goal kick")

              testCase "a goal after another player touched the indirect free kick still counts" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let shooter = ctx.HomeLineup.Profiles.[9].Id
                  let other = ctx.HomeLineup.Profiles.[5].Id

                  let impulse =
                      BallPhysics.createImpulse
                          shooter
                          { X = Pitch.awayGoalX - 0.5<meter>
                            Y = 0.5<meter>
                            Z = 0.0<meter> }
                          { X = 20.0<meterPerSecond>
                            Y = 0.0<meterPerSecond>
                            Z = 0.0<meterPerSecond> }
                          { Top = 0.0<radianPerSecond>
                            Side = 0.0<radianPerSecond>
                            Roll = 0.0<radianPerSecond> }
                          None
                          (StrikeKind.Restart SetPieceKind.IndirectFreeKick)
                          (SimTick.ofSubTicks 0<subtick>)
                          (ExecutionContext.SetPiece SetPieceKind.IndirectFreeKick)

                  BallPhysics.applyImpulse
                      world
                      impulse
                      (TrajectoryIntent.Struck(shooter, 20.0<meterPerSecond>, Vec2.create 0.0<meter> 0.0<meter>, 0.5))
                      (Some 0<subtick>)

                  // A teammate of the taker touches on the way, exactly as the production touch writer does.
                  MatchWorld.updateBall world (fun b ->
                      { b with
                          LastTouch = Some other
                          LastStrike = MatchWorld.touchStrike b other })

                  world.State <-
                      { world.State with
                          Ball =
                              { world.State.Ball with
                                  Position =
                                      { X = Pitch.awayGoalX + 0.2<meter>
                                        Y = 0.5<meter>
                                        Z = 0.0<meter>
                                        Vx = 20.0<meterPerSecond>
                                        Vy = 0.0<meterPerSecond>
                                        Vz = 0.0<meterPerSecond> }
                                  ArrivalGate = Some 0<subtick>
                                  Trajectory =
                                      Some(
                                          TrajectoryIntent.Struck(
                                              shooter,
                                              20.0<meterPerSecond>,
                                              Vec2.create 0.0<meter> 0.0<meter>,
                                              0.5
                                          )
                                      ) } }

                  let buf = buffer ()
                  BallOutcome.step (sctx ctx) (Rng.ofSeed 5UL) world buf |> ignore

                  Expect.exists
                      buf.Events
                      (fun ev ->
                          match ev.Data with
                          | EventData.Goal(ClubSide.Home, _, _, _) -> true
                          | _ -> false)
                      "the touch by another player makes the goal valid") ]
