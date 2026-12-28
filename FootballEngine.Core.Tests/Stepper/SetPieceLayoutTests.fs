namespace FootballEngine.Core.Tests.Stepper

open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Designated takers and the layouts of the restarts H2a owns. Every test names the players the choice must
/// prefer over the nearest one, so a regression to "nearest player" fails a case rather than passing by accident.
module SetPieceLayoutTests =

    let private withProfile (side: ClubSide) (slot: int) (change: PlayerProfile -> PlayerProfile) (ctx: MatchContext) =
        let edit (lineup: Lineup) =
            { lineup with
                Profiles = lineup.Profiles |> Array.mapi (fun i p -> if i = slot then change p else p) }

        match side with
        | ClubSide.Home ->
            { ctx with
                HomeLineup = edit ctx.HomeLineup }
        | ClubSide.Away ->
            { ctx with
                AwayLineup = edit ctx.AwayLineup }

    let private place (world: World) (side: ClubSide) (slot: int) (x: float) (y: float) : unit =
        let frame = (MatchWorld.team world side).Frame
        frame.PosX[slot] <- float32 x
        frame.PosY[slot] <- float32 y

    /// Every player parked in a row far from the play, so only the players a test places matter.
    let private parkAll (world: World) : unit =
        for side in [ ClubSide.Home; ClubSide.Away ] do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                let x = if side = ClubSide.Home then 0.0 else 30.0
                place world side slot x (-30.0 + float slot * 2.5)

    let private spotOf (kind: SetPieceKind) (side: ClubSide) (x: float) (y: float) : Vec2 =
        let sx, sy = MatchMath.restartSpot kind side (x * 1.0<meter>) (y * 1.0<meter>)
        Vec2.create sx sy

    /// Plans a restart on an arranged world. The designated taker is placed on the spot first, as the controller
    /// authorizes only a taker who is within foot reach of it.
    let private planOn (ctx: MatchContext) (world: World) (kind: SetPieceKind) (side: ClubSide) (x: float) (y: float) =
        let spot = spotOf kind side x y

        match SetPieceTakers.executor ctx world kind side spot with
        | ValueSome slot ->
            place world side slot (float spot.X) (float spot.Y)

            let plan =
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

            // A run-up taker stands at his mark until the controller walks him to the ball.
            if RestartPlanner.needsRunUp ctx plan then
                let mark = plan.Targets |> Array.find (fun t -> t.Player = plan.Executor)
                place world side slot (float mark.Position.X) (float mark.Position.Y)

            plan
        | ValueNone -> failtestf "%A has no taker on the pitch" kind

    let private distanceTo (spot: Vec2) (target: RestartTarget) =
        MatchMath.dist spot.X spot.Y target.Position.X target.Position.Y

    let private takerTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLayoutTests.Takers"
            [ testCase "penalty: the best penalty taker is chosen over the nearest player" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withProfile ClubSide.Home 9 (fun p ->
                          { p with
                              Penalty = 95.0f
                              Composure = 95.0f
                              Finishing = 95.0f })

                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 8 40.5 0.0
                  place world ClubSide.Home 9 30.0 12.0
                  let spot = spotOf SetPieceKind.Penalty ClubSide.Home 41.5 0.0

                  Expect.equal
                      (SetPieceTakers.executor ctx world SetPieceKind.Penalty ClubSide.Home spot)
                      (ValueSome 9)
                      "the nearest player (slot 8) is not the penalty taker")

              testCase "direct free kick: the best free-kick taker is chosen over the nearest player" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withProfile ClubSide.Home 6 (fun p ->
                          { p with
                              FreeKick = 95.0f
                              LongShots = 95.0f })

                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 5 26.0 1.0
                  place world ClubSide.Home 6 20.0 8.0
                  let spot = spotOf SetPieceKind.FreeKick ClubSide.Home 28.0 0.0

                  Expect.equal
                      (SetPieceTakers.directFreeKickTaker ctx world ClubSide.Home spot)
                      (ValueSome 6)
                      "the nearest player is not the one who shoots")

              testCase "corner: the best crosser is chosen over the nearest player" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withProfile ClubSide.Home 9 (fun p ->
                          { p with
                              Crossing = 95.0f
                              FreeKick = 95.0f })

                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 10 50.0 30.0
                  place world ClubSide.Home 9 44.0 24.0
                  let spot = spotOf SetPieceKind.Corner ClubSide.Home 52.5 34.0

                  Expect.equal
                      (SetPieceTakers.executor ctx world SetPieceKind.Corner ClubSide.Home spot)
                      (ValueSome 9)
                      "the nearest player is not the best crosser")

              testCase "corner: between equal crossers the foot that bends the ball in takes it" (fun _ ->
                  // Corner at positive y: an attacker facing his goal has it on his left, so a right foot bends it in.
                  let footed (foot: ContactFoot) (p: PlayerProfile) =
                      { p with
                          Crossing = 80.0f
                          FreeKick = 80.0f
                          Morphology =
                              { p.Morphology with
                                  PreferredFoot = foot } }

                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withProfile ClubSide.Home 8 (footed ContactFoot.Left)
                      |> withProfile ClubSide.Home 9 (footed ContactFoot.Right)

                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 8 44.0 26.0
                  place world ClubSide.Home 9 44.0 26.0
                  let spot = spotOf SetPieceKind.Corner ClubSide.Home 52.5 34.0

                  Expect.equal
                      (SetPieceTakers.executor ctx world SetPieceKind.Corner ClubSide.Home spot)
                      (ValueSome 9)
                      "the right-footed player bends the corner in")

              testCase "throw-in: a full back or winger on the flank takes it, not a nearer defender" (fun _ ->
                  let ctx =
                      TestBuilders.defaultCtx ()
                      |> withProfile ClubSide.Home 3 (fun p -> { p with Role = SlotRole.FullBack })

                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  // Slot 1 is a defender right at the spot; the full back stands on the same flank a little further off,
                  // inside the ThrowInFlankReach (15 m) that makes him a flank taker at all.
                  place world ClubSide.Home 1 -1.0 32.0
                  place world ClubSide.Home 3 -12.0 28.0
                  place world ClubSide.Home 8 -40.0 -30.0
                  let spot = spotOf SetPieceKind.ThrowIn ClubSide.Home 0.0 33.7

                  Expect.equal
                      (SetPieceTakers.executor ctx world SetPieceKind.ThrowIn ClubSide.Home spot)
                      (ValueSome 3)
                      "the flank full back throws, the defender and the far winger do not")

              testCase "goal kick: the goalkeeper takes it even when an outfielder is nearer" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 0 -45.0 0.0
                  place world ClubSide.Home 2 -46.0 4.0
                  let spot = spotOf SetPieceKind.GoalKick ClubSide.Home -47.0 0.0

                  Expect.equal
                      (SetPieceTakers.executor ctx world SetPieceKind.GoalKick ClubSide.Home spot)
                      (ValueSome 0)
                      "the keeper takes the goal kick")

              testCase "kick-off: the most advanced striker takes it, not the nearest midfielder" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 8 2.0 0.0
                  place world ClubSide.Home 10 30.0 4.0
                  let spot = spotOf SetPieceKind.KickOff ClubSide.Home 0.0 0.0

                  Expect.equal
                      (SetPieceTakers.executor ctx world SetPieceKind.KickOff ClubSide.Home spot)
                      (ValueSome 10)
                      "the striker takes the kick-off, the midfielder on the centre spot does not") ]

    let private layoutTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLayoutTests.Layouts"
            [ testCase "every planned layout satisfies every restart law on a grid of spots" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  let grid =
                      [ for side in [ ClubSide.Home; ClubSide.Away ] do
                            for x in [ -45.0; -10.0; 20.0; 45.0 ] do
                                for y in [ -34.0; 34.0 ] do
                                    yield SetPieceKind.ThrowIn, side, x, y

                            yield SetPieceKind.KickOff, side, 0.0, 0.0

                            for y in [ -8.0; 0.0; 8.0 ] do
                                yield
                                    SetPieceKind.GoalKick,
                                    side,
                                    float (MatchMath.ownGoalX side) + 5.5 * MatchMath.goalDirection side,
                                    y

                            yield
                                SetPieceKind.Penalty,
                                side,
                                float (MatchMath.goalX side) - 11.0 * MatchMath.goalDirection side,
                                0.0

                            for x, y in [ 20.0, 10.0; -30.0, -15.0; 0.0, 0.0 ] do
                                yield SetPieceKind.DroppedBall, side, x, y ]

                  for kind, side, x, y in grid do
                      let world = TestBuilders.minimalWorld ()
                      parkAll world
                      let plan = planOn ctx world kind side x y
                      let validation = RestartRules.validate ctx world plan

                      Expect.isTrue
                          validation.Valid
                          $"{kind} for {side} at ({x}, {y}): {validation.Violations |> List.map _.Rule}")

              testCase "corner: a taker who starts beyond target reach is still sent to the ball" (fun _ ->
                  // Regression: the reach cap shortened the taker's mark toward where he stood, and the corner waited
                  // for a taker who could never be at the ball (seed 102 stalled for 37 minutes).
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world

                  for slot in MatchWorld.activeSlots world.Home.Frame do
                      place world ClubSide.Home slot -45.0 (-30.0 + float slot * 2.5)

                  let plan =
                      RestartPlanner.plan
                          ctx
                          world
                          (RestartId 1UL)
                          (RestartCause.Foul(None, None))
                          SetPieceKind.Corner
                          ClubSide.Home
                          52.5<meter>
                          34.0<meter>
                          0<subtick>
                      |> Result.defaultWith (fun error -> failtestf "corner planning failed: %A" error)

                  let mark = plan.Targets |> Array.find (fun t -> t.Player = plan.Executor)
                  let cfg = ctx.Config.SetPiece

                  let start =
                      match MatchWorld.slotOf ctx ClubSide.Home plan.Executor with
                      | ValueSome slot -> world.Home.Frame.PosX[slot], world.Home.Frame.PosY[slot]
                      | ValueNone -> failtest "the taker is on the pitch"

                  Expect.isGreaterThan
                      (MatchMath.dist
                          plan.Spot.X
                          plan.Spot.Y
                          (float (fst start) * 1.0<meter>)
                          (float (snd start) * 1.0<meter>))
                      (float cfg.MaxTargetDistance)
                      "the taker starts beyond target reach"

                  Expect.isLessThanOrEqual
                      (distanceTo plan.Spot mark)
                      (float cfg.CornerTakerOffset + float ctx.Config.Ball.FootReach)
                      "the taker's mark is at the ball")

              testCase "throw-in: three receivers stand 5 to 16 m from the ball, each with a marker" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world

                  for slot in 1..10 do
                      place world ClubSide.Home slot (-12.0 + float slot * 1.5) (14.0 + float slot * 1.5)

                  let plan = planOn ctx world SetPieceKind.ThrowIn ClubSide.Home 0.0 33.7
                  let spot = plan.Spot

                  let receivers =
                      plan.Targets
                      |> Array.filter (fun t ->
                          t.Side = ClubSide.Home
                          && (t.Role = RestartRole.Receiver || t.Role = RestartRole.ShortOption))

                  Expect.hasLength receivers 3 "three options show for the throw"

                  for receiver in receivers do
                      let d = distanceTo spot receiver
                      Expect.isTrue (d >= 5.0 && d <= 16.0) $"receiver {receiver.Player} stands {d:F1} m from the ball"

                      let marked =
                          plan.Targets
                          |> Array.exists (fun t ->
                              t.Side = ClubSide.Away && t.Role = RestartRole.Marker receiver.Player)

                      Expect.isTrue marked $"receiver {receiver.Player} has an opponent marking him")

              testCase "goal kick: the keeper plays short to a centre back when nobody presses him" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  place world ClubSide.Home 1 -44.0 -10.0
                  place world ClubSide.Home 4 -44.0 10.0
                  let plan = planOn ctx world SetPieceKind.GoalKick ClubSide.Home -47.0 0.0

                  match plan.Action with
                  | RestartAction.RestartPass receiver ->
                      let centreBacks = [ ctx.HomeLineup.Profiles.[1].Id; ctx.HomeLineup.Profiles.[4].Id ]
                      Expect.isTrue (List.contains receiver centreBacks) "the short pass goes to a centre back"
                      Expect.isFalse (RestartPlanner.needsRunUp ctx plan) "a short pass needs no run-up"
                  | other -> failtestf "expected a short pass, got %A" other)

              testCase
                  "goal kick: the keeper kicks long to the best header when both centre backs are pressed"
                  (fun _ ->
                      let ctx =
                          TestBuilders.defaultCtx ()
                          |> withProfile ClubSide.Home 10 (fun p ->
                              { p with
                                  Heading = 100.0f
                                  JumpingReach = 100.0f
                                  Strength = 100.0f })

                      let world = TestBuilders.minimalWorld ()
                      parkAll world
                      place world ClubSide.Home 1 -44.0 -10.0
                      place world ClubSide.Home 4 -44.0 10.0
                      // Two opponents close to each centre back's mark: both are pressed.
                      place world ClubSide.Away 1 -40.0 -18.0
                      place world ClubSide.Away 2 -38.0 -14.0
                      place world ClubSide.Away 3 -40.0 16.0
                      place world ClubSide.Away 4 -38.0 14.0
                      let plan = planOn ctx world SetPieceKind.GoalKick ClubSide.Home -47.0 0.0

                      match plan.Action with
                      | RestartAction.RestartClearance(x, y) ->
                          let header = ctx.HomeLineup.Profiles.[10].Id

                          let target = plan.Targets |> Array.find (fun t -> t.Player = header)

                          Expect.equal
                              target.Role
                              RestartRole.Receiver
                              "the best header is the target of the long kick"

                          Expect.isTrue (ValueOption.isSome target.Run) "he runs to the landing point"

                          let keeper = plan.Targets |> Array.find (fun t -> t.Player = plan.Executor)

                          Expect.isTrue (RestartPlanner.needsRunUp ctx plan) "the keeper runs up to a long kick"

                          Expect.isLessThan keeper.Position.X plan.Spot.X "from behind the ball"

                          Expect.equal
                              target.Run
                              (ValueSome(Vec2.create x y))
                              "the run is the landing point of the kick"
                      | other -> failtestf "expected a long clearance, got %A" other)

              testCase "penalty: attackers and defenders alternate on the arc outside the area" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world

                  for slot in 1..10 do
                      place world ClubSide.Home slot (5.0 + float slot) (-20.0 + float slot * 4.0)
                      place world ClubSide.Away slot (12.0 + float slot * 0.5) (-18.0 + float slot * 3.8)

                  let plan = planOn ctx world SetPieceKind.Penalty ClubSide.Home 41.5 0.0
                  let arcX = float (MatchMath.goalX ClubSide.Home) - 18.0

                  let arc =
                      plan.Targets
                      |> Array.filter (fun t -> t.Role = RestartRole.Support && abs (float t.Position.X - arcX) < 0.01)
                      |> Array.sortBy (fun t -> float t.Position.Y)

                  Expect.isGreaterThan arc.Length 4 "the arc is filled"

                  let attackersWithDefender =
                      arc
                      |> Array.mapi (fun i t ->
                          let neighbours =
                              [ if i > 0 then
                                    arc.[i - 1]
                                if i < arc.Length - 1 then
                                    arc.[i + 1] ]

                          t.Side = ClubSide.Home
                          && neighbours |> List.exists (fun n -> n.Side = ClubSide.Away))
                      |> Array.filter id
                      |> Array.length

                  let attackers =
                      arc |> Array.filter (fun t -> t.Side = ClubSide.Home) |> Array.length

                  Expect.equal attackersWithDefender attackers "every attacker on the arc has a defender beside him")

              testCase "kick-off: the own side stays in its half and the backward pass goes 10 m back" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  let plan = planOn ctx world SetPieceKind.KickOff ClubSide.Home 0.0 0.0
                  let d = MatchMath.goalDirection ClubSide.Home

                  for target in plan.Targets |> Array.filter (fun t -> t.Side = ClubSide.Home) do
                      Expect.isTrue (float target.Position.X * d <= 1.0) $"{target.Player} stays in his own half"

                  let receiver = plan.Targets |> Array.find (fun t -> t.Role = RestartRole.Receiver)

                  Expect.isLessThanOrEqual
                      (float receiver.Position.X * d)
                      -9.9
                      "the receiver stands about 10 m into his own half"

                  let validation = RestartRules.validate ctx world plan
                  Expect.isTrue validation.Valid "and the kick-off is legal") ]

    let private controlTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLayoutTests.NegativeControls"
            [ testCase "penalty: an attacker moved into the area is rejected by the area law" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  let plan = planOn ctx world SetPieceKind.Penalty ClubSide.Home 41.5 0.0

                  let moved =
                      let intruder =
                          plan.Targets
                          |> Array.find (fun t -> t.Side = ClubSide.Away && t.Role = RestartRole.Support)

                      { plan with
                          Targets =
                              plan.Targets
                              |> Array.map (fun t ->
                                  if t.Player = intruder.Player then
                                      { t with
                                          Position = Vec2.create 45.0<meter> 0.0<meter> }
                                  else
                                      t) }

                  let violations =
                      (RestartRules.validate ctx world moved).Violations |> List.map _.Rule

                  Expect.isTrue (List.contains RestartRules.Rule.PenaltyArea violations) "the area law catches him")

              testCase "goal kick: an opponent moved into the kicking team's area is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  let plan = planOn ctx world SetPieceKind.GoalKick ClubSide.Home -47.0 0.0

                  let moved =
                      let intruder =
                          plan.Targets
                          |> Array.find (fun t -> t.Side = ClubSide.Away && t.Role = RestartRole.Support)

                      { plan with
                          Targets =
                              plan.Targets
                              |> Array.map (fun t ->
                                  if t.Player = intruder.Player then
                                      { t with
                                          Position = Vec2.create -45.0<meter> 0.0<meter> }
                                  else
                                      t) }

                  let violations =
                      (RestartRules.validate ctx world moved).Violations |> List.map _.Rule

                  Expect.isTrue (List.contains RestartRules.Rule.GoalKickArea violations) "the area law catches him") ]

    // ---- Corners and free kicks ----

    let private dist (a: Vec2) (b: Vec2) = MatchMath.dist a.X a.Y b.X b.Y

    let private runOf (target: RestartTarget) : Vec2 =
        match target.Run with
        | ValueSome run -> run
        | ValueNone -> failtestf "%A is a runner without a run point" target.Player

    let private depthFrom (side: ClubSide) (p: Vec2) =
        (float (MatchMath.goalX side) - float p.X) * MatchMath.goalDirection side

    let private withScore (world: World) (tick: int<subtick>) (home: int) (away: int) : unit =
        world.State <-
            { world.State with
                Tick = tick
                HomeScore = home
                AwayScore = away }

    let private withRole (role: RestartRole) (side: ClubSide) (plan: RestartPlan) : RestartTarget array =
        plan.Targets |> Array.filter (fun t -> t.Side = side && t.Role = role)

    /// A corner or free kick for the home side with both routines chosen.
    let private planWith attack defence kind x y =
        let ctx = TestBuilders.defaultCtx ()
        let world = TestBuilders.minimalWorld ()

        world.Home.Tactics <-
            { world.Home.Tactics with
                SetPieceAttack = attack }

        world.Away.Tactics <-
            { world.Away.Tactics with
                SetPieceDefence = defence }

        ctx, world, planOn ctx world kind ClubSide.Home x y

    let private routineTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLayoutTests.Routines"
            [ testCase "the attacking routine decides where the best header runs and the ball goes" (fun _ ->
                  for kind, x, y in [ SetPieceKind.Corner, 52.5, 34.0; SetPieceKind.FreeKick, 40.0, 24.0 ] do
                      let targetOf attack =
                          let _, _, plan = planWith attack DefendingRoutine.Mixed kind x y

                          match plan.Action with
                          | RestartAction.RestartCross(_, y) -> float y
                          | other -> failtestf "%A with %A should be crossed, got %A" kind attack other

                      // The kick comes from positive Y, so the near post is on that side.
                      Expect.isGreaterThan (targetOf AttackingRoutine.NearPost) 0.0 $"{kind}: near post"
                      Expect.isLessThan (targetOf AttackingRoutine.FarPost) 0.0 $"{kind}: far post")

              testCase
                  "a short routine is played to a team-mate near the ball, from a corner and from a wide free kick"
                  (fun _ ->
                      for kind, x, y in [ SetPieceKind.Corner, 52.5, 34.0; SetPieceKind.FreeKick, 40.0, 24.0 ] do
                          let _, _, plan = planWith AttackingRoutine.Short DefendingRoutine.Mixed kind x y

                          match plan.Action with
                          | RestartAction.RestartPass receiver ->
                              let target = plan.Targets |> Array.find (fun t -> t.Player = receiver)

                              Expect.isLessThanOrEqual
                                  (distanceTo plan.Spot target)
                                  (20.0 + 1e-3)
                                  $"{kind}: he is close"
                          | other -> failtestf "%A should be played short, got %A" kind other)

              testCase
                  "the defending routine decides who holds the line, who marks and who stays up at a corner"
                  (fun _ ->
                      let shape defence =
                          let _, _, plan =
                              planWith AttackingRoutine.NearPost defence SetPieceKind.Corner 52.5 34.0

                          let markers =
                              plan.Targets
                              |> Array.filter (fun t ->
                                  t.Side = ClubSide.Away
                                  && (match t.Role with
                                      | RestartRole.Marker _ -> true
                                      | _ -> false))

                          (withRole RestartRole.ZonalDefender ClubSide.Away plan).Length,
                          markers.Length,
                          (withRole RestartRole.RestDefence ClubSide.Away plan).Length

                      let zonal, markers, forward = shape DefendingRoutine.Mixed
                      let fullZonal, fewMarkers, _ = shape DefendingRoutine.Zonal
                      let oneZonal, manyMarkers, _ = shape DefendingRoutine.ManToMan
                      let _, stillMarked, twoForward = shape DefendingRoutine.StayForward

                      Expect.isGreaterThan fullZonal zonal "a zonal side fills the six-yard line"
                      Expect.isLessThan fewMarkers markers "and marks fewer runners"
                      Expect.isLessThan oneZonal zonal "a side marking man to man empties the line"
                      Expect.isGreaterThan manyMarkers markers "to mark more men"
                      Expect.equal forward 1 "usually one man waits for the counter"
                      Expect.equal twoForward 2 "two wait when the manager asks for it"
                      Expect.equal stillMarked markers "and no runner is left free for it")

              testCase "every pair of routines satisfies every restart law, and only a chosen one is called" (fun _ ->
                  for attack in AttackingRoutine.all do
                      for defence in DefendingRoutine.all do
                          for kind, x, y in
                              [ SetPieceKind.Corner, 52.5, 34.0
                                SetPieceKind.Corner, 52.5, -34.0
                                SetPieceKind.FreeKick, 40.0, 24.0
                                SetPieceKind.IndirectFreeKick, 27.5, -6.0 ] do
                              let ctx, world, plan = planWith attack defence kind x y
                              let validation = RestartRules.validate ctx world plan

                              Expect.isTrue
                                  validation.Valid
                                  $"{attack}/{defence} {kind} at {x}, {y}: {validation.Violations |> List.map (fun v -> v.Rule, v.Detail)}"

                              let expected =
                                  [ if attack <> AttackingRoutine.Mixed then
                                        ClubSide.Home, RoutineCall.Attack attack
                                    if defence <> DefendingRoutine.Mixed then
                                        ClubSide.Away, RoutineCall.Defend defence ]

                              Expect.equal
                                  (SetPieceLayout.routines ctx world kind ClubSide.Home plan.Spot)
                                  expected
                                  "the call names what each side does"

                  let ctx, world, _ =
                      planWith AttackingRoutine.NearPost DefendingRoutine.Zonal SetPieceKind.Corner 52.5 34.0

                  Expect.isEmpty
                      (SetPieceLayout.routines
                          ctx
                          world
                          SetPieceKind.ThrowIn
                          ClubSide.Home
                          (Vec2.create 10.0<meter> 34.0<meter>))
                      "a throw-in has no routine") ]

    let private cornerAndFreeKickTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLayoutTests.CornersAndFreeKicks"
            [ testCase
                  "corner: four runners attack zones inside the area, each one marked, and the plan is legal"
                  (fun _ ->
                      let ctx = TestBuilders.defaultCtx ()

                      for side in [ ClubSide.Home; ClubSide.Away ] do
                          let opp = MatchWorld.oppOf side

                          for y in [ -34.0; 34.0 ] do
                              let world = TestBuilders.minimalWorld ()

                              let plan =
                                  planOn ctx world SetPieceKind.Corner side (float (MatchMath.goalX side)) y

                              let validation = RestartRules.validate ctx world plan

                              Expect.isTrue
                                  validation.Valid
                                  $"corner {side} y={y}: {validation.Violations |> List.map (fun v -> v.Rule, v.Detail)}"

                              let runners = withRole RestartRole.Runner side plan
                              Expect.equal runners.Length 4 $"four runners for {side} y={y}"

                              for runner in runners do
                                  let run = runOf runner

                                  Expect.isTrue
                                      (Pitch.isInPenaltyArea side run.X run.Y)
                                      $"the run point {run.X}, {run.Y} is outside the area"

                                  let marked =
                                      plan.Targets
                                      |> Array.exists (fun t ->
                                          t.Side = opp && t.Role = RestartRole.Marker runner.Player)

                                  Expect.isTrue marked $"runner {runner.Player} has no marker"

                              let keeper = withRole RestartRole.Goalkeeper opp plan |> Array.head
                              let d = MatchMath.goalDirection side
                              let gx = float (MatchMath.goalX side)

                              Expect.isTrue
                                  (abs (float keeper.Position.X - (gx - 0.5 * d)) < 1e-3)
                                  "the keeper stands half a metre off his line"

                              let zonal = withRole RestartRole.ZonalDefender opp plan
                              Expect.equal zonal.Length 3 "three zonal defenders"

                              for z in zonal do
                                  Expect.isTrue
                                      (abs (
                                          float z.Position.X
                                          - (gx - float ctx.Config.SetPiece.Layout.CornerZonalDepth * d)
                                      ) < 1e-3)
                                      "a zonal defender stands on the configured zonal line"

                              for t in plan.Targets do
                                  if t.Side = opp then
                                      Expect.isTrue
                                          (dist plan.Spot t.Position >= 9.15 - 1e-6)
                                          $"{t.Role} is inside 9.15 m of the corner")

              testCase "corner: a fifth runner joins when the side is level after minute 80" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  withScore world 194400<subtick> 1 1
                  let plan = planOn ctx world SetPieceKind.Corner ClubSide.Home 52.5 34.0
                  Expect.equal (withRole RestartRole.Runner ClubSide.Home plan).Length 5 "five runners when level late")

              testCase "corner: the side that is ahead late keeps four runners" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  withScore world 194400<subtick> 2 1
                  let plan = planOn ctx world SetPieceKind.Corner ClubSide.Home 52.5 34.0
                  Expect.equal (withRole RestartRole.Runner ClubSide.Home plan).Length 4 "four runners when ahead")

              testCase "corner: the same restart always names the same action" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let first = planOn ctx world SetPieceKind.Corner ClubSide.Home 52.5 (-34.0)
                  let second = planOn ctx world SetPieceKind.Corner ClubSide.Home 52.5 (-34.0)
                  Expect.equal first.Action second.Action "replanning changed the action")

              testCase "corner: deliveries vary and the best header attacks the zone they are swung to" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  let crosses =
                      [ for i in 1..80 do
                            let world = TestBuilders.minimalWorld ()
                            planOn ctx world SetPieceKind.Corner ClubSide.Home 52.5 34.0 |> ignore

                            let plan =
                                RestartPlanner.plan
                                    ctx
                                    world
                                    (RestartId(uint64 i))
                                    (RestartCause.Foul(None, None))
                                    SetPieceKind.Corner
                                    ClubSide.Home
                                    52.5<meter>
                                    34.0<meter>
                                    (i * 977<subtick>)
                                |> Result.defaultWith (fun error -> failtestf "corner planning failed: %A" error)

                            match plan.Action with
                            | RestartAction.RestartCross(x, y) -> yield x, y, plan
                            | _ -> () ]

                  let zones = crosses |> List.countBy (fun (x, y, _) -> x, y)
                  Expect.hasLength zones 4 "near post, centre, far post and penalty spot"

                  for _, count in zones do
                      Expect.isLessThan count (crosses.Length * 2 / 3) "no zone takes most of them"

                  let attackers =
                      crosses
                      |> List.map (fun (x, y, plan) ->
                          withRole RestartRole.Runner ClubSide.Home plan
                          |> Array.minBy (fun t ->
                              match t.Run with
                              | ValueSome z -> MatchMath.dist z.X z.Y x y
                              | ValueNone -> infinity)
                          |> _.Player)
                      |> List.distinct

                  Expect.hasLength attackers 1 "the same man goes to every one of them")

              testCase "direct free kick: the wall size follows the table by distance and lateral position" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  let cases =
                      [ "central 20 m", (32.5, 0.0), 5
                        "central 26 m", (26.5, 0.0), 3
                        "central 29 m", (23.5, 0.0), 3
                        "wide 20 m", (44.9, 18.5), 2
                        "wide 28 m", (31.48, 18.5), 1 ]

                  for label, (x, y), expected in cases do
                      let world = TestBuilders.minimalWorld ()
                      let plan = planOn ctx world SetPieceKind.FreeKick ClubSide.Home x y
                      let walls = withRole RestartRole.Wall ClubSide.Away plan

                      Expect.equal walls.Length expected $"{label}: wall size"

                      let validation = RestartRules.validate ctx world plan
                      Expect.isTrue validation.Valid $"{label}: {validation.Violations |> List.map _.Rule}")

              testCase
                  "direct free kick: the first wall man stands on the ball's line to the near post, the wall stays off the ball"
                  (fun _ ->
                      let ctx = TestBuilders.defaultCtx ()
                      let world = TestBuilders.minimalWorld ()
                      let plan = planOn ctx world SetPieceKind.FreeKick ClubSide.Home 32.5 0.0
                      let spot = plan.Spot
                      let postX = float (MatchMath.goalX ClubSide.Home)
                      let postY = float Pitch.GoalHalfWidth
                      let len = sqrt ((postX - float spot.X) ** 2.0 + (postY - float spot.Y) ** 2.0)

                      let ux = (postX - float spot.X) / len
                      let uy = (postY - float spot.Y) / len

                      let required =
                          float ctx.Config.SetPiece.WallDistance
                          + float ctx.Config.SetPiece.TargetTolerance

                      let expected =
                          Vec2.create
                              ((float spot.X + ux * required) * 1.0<meter>)
                              ((float spot.Y + uy * required) * 1.0<meter>)

                      let walls = withRole RestartRole.Wall ClubSide.Away plan

                      let first = walls |> Array.minBy (fun w -> dist expected w.Position)

                      Expect.isTrue
                          (dist expected first.Position < 0.05)
                          $"first wall man at {first.Position.X}, {first.Position.Y}, expected {expected.X}, {expected.Y}"

                      Expect.isTrue
                          (abs (dist spot first.Position - required) <= 0.3)
                          "the first wall man stands at the wall distance from the ball"

                      for w in walls do
                          let d = distanceTo spot w
                          Expect.isTrue (d >= 9.15) $"wall man at {d} m from the ball")

              testCase
                  "direct free kick: the keeper stands on the goal line on the side away from the near post"
                  (fun _ ->
                      let ctx = TestBuilders.defaultCtx ()
                      let world = TestBuilders.minimalWorld ()
                      let plan = planOn ctx world SetPieceKind.FreeKick ClubSide.Home 44.9 18.5
                      let keeper = withRole RestartRole.Goalkeeper ClubSide.Away plan |> Array.head

                      Expect.isTrue
                          (abs (float keeper.Position.X - float (MatchMath.goalX ClubSide.Home)) < 1e-3)
                          "the keeper is on the goal line"

                      Expect.isTrue
                          (float keeper.Position.Y < 0.0)
                          "the keeper covers the far half, away from the near post at positive y"

                      let validation = RestartRules.validate ctx world plan
                      Expect.isTrue validation.Valid "the direct free kick is legal")

              testCase "free kick is shot at goal only when direct; an indirect free kick is never shot" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  let direct =
                      planOn ctx (TestBuilders.minimalWorld ()) SetPieceKind.FreeKick ClubSide.Home 32.5 0.0

                  Expect.isTrue
                      (match direct.Action with
                       | RestartAction.RestartShot _ -> true
                       | _ -> false)
                      "a direct free kick at 20 m is a shot"

                  for x, y in [ 32.5, 0.0; 26.5, 6.0; 40.0, -4.0 ] do
                      let indirect =
                          planOn ctx (TestBuilders.minimalWorld ()) SetPieceKind.IndirectFreeKick ClubSide.Home x y

                      Expect.isTrue
                          (match indirect.Action with
                           | RestartAction.RestartShot _ -> false
                           | _ -> true)
                          $"an indirect free kick at ({x}, {y}) is shot at goal")

              testCase
                  "crossed free kick: the runners start on or behind the defensive line, and the ball is crossed"
                  (fun _ ->
                      let ctx = TestBuilders.defaultCtx ()
                      let world = TestBuilders.minimalWorld ()
                      let plan = planOn ctx world SetPieceKind.FreeKick ClubSide.Home 40.0 24.0

                      Expect.isTrue
                          (match plan.Action with
                           | RestartAction.RestartCross _ -> true
                           | _ -> false)
                          "a wide free kick is crossed"

                      let runners = withRole RestartRole.Runner ClubSide.Home plan

                      let lineDepths =
                          withRole RestartRole.ZonalDefender ClubSide.Away plan
                          |> Array.map (fun t -> depthFrom ClubSide.Home t.Position)
                          |> Array.sort

                      Expect.isTrue (lineDepths.Length >= 2) "the defence holds a line"
                      let secondLast = lineDepths.[1]

                      for runner in runners do
                          Expect.isTrue
                              (depthFrom ClubSide.Home runner.Position >= secondLast - 1e-3)
                              $"runner {runner.Player} is offside: depth {depthFrom ClubSide.Home runner.Position}, second-last {secondLast}"

                      let validation = RestartRules.validate ctx world plan
                      Expect.isTrue validation.Valid "the crossed free kick is legal")

              testCase "short free kick from the own half: the ball goes to a team-mate 8 to 20 m away" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  parkAll world
                  // The taker is the nearest outfielder, so the receiver stands 12 m out with the taker one metre from the spot.
                  place world ClubSide.Home 6 -21.0 5.0
                  place world ClubSide.Home 5 -8.0 5.0
                  let plan = planOn ctx world SetPieceKind.FreeKick ClubSide.Home -20.0 5.0

                  match plan.Action with
                  | RestartAction.RestartPass receiver ->
                      let target = plan.Targets |> Array.find (fun t -> t.Player = receiver)
                      let d = distanceTo plan.Spot target

                      Expect.isTrue (d >= 8.0 && d <= 20.0) $"the receiver is {d} m away"
                  | other -> failtestf "a short free kick should be passed, got %A" other

                  Expect.isTrue (RestartRules.validate ctx world plan).Valid "the short free kick is legal")

              testCase "indirect free kick 7 m from goal: the wall stands on the goal line between the posts" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let plan = planOn ctx world SetPieceKind.IndirectFreeKick ClubSide.Home 45.5 0.0
                  let walls = withRole RestartRole.Wall ClubSide.Away plan

                  Expect.equal walls.Length 2 "two men in the wall"

                  for w in walls do
                      Expect.isTrue
                          (abs (float w.Position.X - float (MatchMath.goalX ClubSide.Home)) < 1e-3
                           && abs (float w.Position.Y) <= float Pitch.GoalHalfWidth)
                          $"wall man at {w.Position.X}, {w.Position.Y} is off the goal line between the posts"

                  let validation = RestartRules.validate ctx world plan
                  Expect.isTrue validation.Valid $"{validation.Violations |> List.map _.Rule}")

              testCase "free kick kind is decided from the spot: direct, crossed or short" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  let play kind x y =
                      let spot = spotOf kind ClubSide.Home x y

                      SetPieceTakers.freeKickPlay ctx AttackingRoutine.Mixed ClubSide.Home kind spot

                  Expect.equal
                      (play SetPieceKind.FreeKick 30.0 0.0)
                      SetPieceTakers.FreeKickPlay.Direct
                      "22.5 m central"

                  Expect.equal
                      (play SetPieceKind.FreeKick 21.5 0.0)
                      SetPieceTakers.FreeKickPlay.Short
                      "beyond 30 m and central"

                  Expect.equal
                      (play SetPieceKind.FreeKick 44.9 18.5)
                      SetPieceTakers.FreeKickPlay.Direct
                      "wide but in range"

                  Expect.equal
                      (play SetPieceKind.FreeKick 40.0 24.0)
                      SetPieceTakers.FreeKickPlay.Crossed
                      "wide and too lateral to shoot"

                  Expect.equal
                      (play SetPieceKind.IndirectFreeKick 45.5 0.0)
                      SetPieceTakers.FreeKickPlay.Crossed
                      "indirect within 30 m"

                  Expect.equal
                      (play SetPieceKind.IndirectFreeKick 20.0 0.0)
                      SetPieceTakers.FreeKickPlay.Short
                      "indirect beyond 30 m"

                  Expect.equal (play SetPieceKind.FreeKick -20.0 5.0) SetPieceTakers.FreeKickPlay.Short "own half")

              testCase "every corner and free kick layout satisfies every restart law on a grid of spots" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()

                  for side in [ ClubSide.Home; ClubSide.Away ] do
                      let d = MatchMath.goalDirection side
                      let g = float (MatchMath.goalX side)

                      let spots =
                          [ SetPieceKind.Corner, 0.0, 34.0
                            SetPieceKind.Corner, 0.0, -34.0
                            SetPieceKind.FreeKick, 7.0, 0.0
                            SetPieceKind.FreeKick, 20.0, 0.0
                            SetPieceKind.FreeKick, 26.0, 0.0
                            SetPieceKind.FreeKick, 29.0, 0.0
                            SetPieceKind.FreeKick, 20.0, 18.5
                            SetPieceKind.FreeKick, 28.0, 18.5
                            SetPieceKind.FreeKick, 12.5, 24.0
                            SetPieceKind.FreeKick, 40.0, -24.0
                            SetPieceKind.FreeKick, 60.0, 0.0
                            SetPieceKind.IndirectFreeKick, 7.0, 0.0
                            SetPieceKind.IndirectFreeKick, 25.0, -6.0
                            SetPieceKind.IndirectFreeKick, 35.0, 0.0 ]

                      for kind, depth, y in spots do
                          let x = g - depth * d
                          let world = TestBuilders.minimalWorld ()
                          let plan = planOn ctx world kind side x y
                          let validation = RestartRules.validate ctx world plan

                          Expect.isTrue
                              validation.Valid
                              $"{kind} for {side} at depth {depth}, y {y}: {validation.Violations |> List.map (fun v -> v.Rule, v.Detail)}")

              testCase "negative control: a direct free kick wall man moved to 8 m is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let plan = planOn ctx world SetPieceKind.FreeKick ClubSide.Home 32.5 0.0
                  let wall = withRole RestartRole.Wall ClubSide.Away plan |> Array.head
                  let spot = plan.Spot
                  let dx = float (MatchMath.goalX ClubSide.Home) - float spot.X
                  let dy = float Pitch.GoalHalfWidth - float spot.Y
                  let len = sqrt (dx * dx + dy * dy)

                  let near =
                      Vec2.create
                          ((float spot.X + dx / len * 8.0) * 1.0<meter>)
                          ((float spot.Y + dy / len * 8.0) * 1.0<meter>)

                  let moved =
                      { plan with
                          Targets =
                              plan.Targets
                              |> Array.map (fun t ->
                                  if t.Player = wall.Player then
                                      { t with Position = near }
                                  else
                                      t) }

                  let rules = (RestartRules.validate ctx world moved).Violations |> List.map _.Rule

                  Expect.isTrue
                      (List.contains RestartRules.Rule.OpponentDistance rules)
                      "the wall distance catches him")

              testCase
                  "a keeper may leave his line for a free kick, but not to stand inside the minimum distance"
                  (fun _ ->
                      let ctx = TestBuilders.defaultCtx ()

                      let verdictAt spotX spotY keeperX =
                          let world = TestBuilders.minimalWorld ()
                          let plan = planOn ctx world SetPieceKind.IndirectFreeKick ClubSide.Home spotX spotY

                          let moved =
                              { plan with
                                  Targets =
                                      plan.Targets
                                      |> Array.map (fun t ->
                                          if t.Side = ClubSide.Away && t.Role = RestartRole.Goalkeeper then
                                              { t with
                                                  Position = Vec2.create (keeperX * 1.0<meter>) 0.0<meter> }
                                          else
                                              t) }

                          (RestartRules.validate ctx world moved).Violations
                          |> List.exists (fun v -> v.Rule = RestartRules.Rule.GoalLineException)

                      Expect.isFalse (verdictAt 27.5 -6.0 50.5) "two metres off his line, 23 m from the ball"
                      Expect.isTrue (verdictAt 45.5 0.0 50.5) "two metres off his line, 5 m from the ball")

              testCase "negative control: a goal-line wall man moved off the line is rejected" (fun _ ->
                  let ctx = TestBuilders.defaultCtx ()
                  let world = TestBuilders.minimalWorld ()
                  let plan = planOn ctx world SetPieceKind.IndirectFreeKick ClubSide.Home 45.5 0.0
                  let wall = withRole RestartRole.Wall ClubSide.Away plan |> Array.head

                  let moved =
                      { plan with
                          Targets =
                              plan.Targets
                              |> Array.map (fun t ->
                                  if t.Player = wall.Player then
                                      { t with
                                          Position = Vec2.create 46.0<meter> 0.0<meter> }
                                  else
                                      t) }

                  let rules = (RestartRules.validate ctx world moved).Violations |> List.map _.Rule

                  Expect.isTrue
                      (List.contains RestartRules.Rule.GoalLineException rules)
                      "the goal-line law catches him") ]

    let layoutAndTakerTests =
        testList
            "FootballEngine.Core.Stepper.SetPieceLayoutTests"
            [ takerTests; layoutTests; controlTests; cornerAndFreeKickTests; routineTests ]
