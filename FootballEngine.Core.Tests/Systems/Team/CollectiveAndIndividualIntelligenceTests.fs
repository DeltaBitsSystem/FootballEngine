namespace FootballEngine.Core.Tests.Systems.Team

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module CollectiveAndIndividualIntelligenceTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let tests =
        testList
            "FootballEngine.Core.Systems.Team.CollectiveAndIndividualIntelligenceTests"
            [ testCase "SpatialControl awards high control to the team that wins the physical arrival race"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  // Place Home slot 5 near (20, 10) running toward (28, 10); Away players far back.
                  world.Home.Frame.PosX.[5] <- 20.0f
                  world.Home.Frame.PosY.[5] <- 10.0f
                  world.Home.Frame.VelX.[5] <- 6.0f
                  world.Home.Frame.VelY.[5] <- 0.0f

                  for s in MatchWorld.activeSlots world.Away.Frame do
                      world.Away.Frame.PosX.[s] <- -30.0f
                      world.Away.Frame.PosY.[s] <- 0.0f
                      world.Away.Frame.VelX.[s] <- 0.0f
                      world.Away.Frame.VelY.[s] <- 0.0f

                  let homeCtrl =
                      SpatialControl.controlAt ctx world ClubSide.Home -1 28.0<meter> 10.0<meter>

                  Expect.isGreaterThan homeCtrl 0.85 $"Home should dominate arrival at (28,10), got {homeCtrl:F3}"

                  // Now place Away slot 4 right on (28, 10).
                  world.Away.Frame.PosX.[4] <- 28.0f
                  world.Away.Frame.PosY.[4] <- 10.0f

                  let contested =
                      SpatialControl.controlAt ctx world ClubSide.Home -1 28.0<meter> 10.0<meter>

                  Expect.isLessThan contested 0.25 $"Away on the spot should control (28,10), got {contested:F3}"

              testCase
                  "Directional perception narrows under pressure/fatigue, detects blind-side press and gates unseen far teammates"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let home = world.Home.Frame
                  let away = world.Away.Frame
                  // Home carrier at (0, 0) facing +X (0 rad), stale scan memory.
                  home.PosX.[5] <- 0.0f
                  home.PosY.[5] <- 0.0f
                  home.BodyFacing.[5] <- 0.0f
                  home.ScanFreshness.[5] <- 0.1f
                  home.Condition.[5] <- 0.45f
                  // Teammate 6 directly ahead at (18, 0); teammate 7 far behind at (-22, 0).
                  home.PosX.[6] <- 18.0f
                  home.PosY.[6] <- 0.0f
                  home.PosX.[7] <- -22.0f
                  home.PosY.[7] <- 0.0f
                  // Opponent pressing from directly behind at (-2.0, 0).
                  away.PosX.[4] <- -2.0f
                  away.PosY.[4] <- 0.0f

                  MatchWorld.updateBall world (fun b ->
                      { b with
                          Control = BallControl.Controlled(ClubSide.Home, world.Home.RosterIds.[5])
                          Position =
                              { b.Position with
                                  X = 0.0<meter>
                                  Y = 0.0<meter> } })

                  PlayerPerception.step sctx (Rng.ofSeed 1UL) world (buffer ()) |> ignore

                  Expect.isTrue
                      home.BlindSidePress.[5]
                      "opponent pressing from behind with stale scan triggers BlindSidePress"

                  let mask = home.PerceivedTeammates.[5]
                  Expect.isTrue (((mask >>> 6) &&& 1UL) = 1UL) "teammate in front inside vision cone is perceived"

                  Expect.isFalse
                      (((mask >>> 7) &&& 1UL) = 1UL)
                      "far blind-side teammate without fresh scan is not perceived"

              testCase
                  "CollectiveAttack arms a 1-2 wall pass when a pressed carrier has a support link and high-control return pocket"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let home = world.Home.Frame
                  let away = world.Away.Frame
                  // Move away defenders far back, toward their own goal, except one presser right on Home slot 5: the
                  // offside line is then deep and the return pocket ahead of the carrier is open.
                  let toGoal = float32 (MatchMath.goalDirection ClubSide.Home)

                  for s in MatchWorld.activeSlots away do
                      away.PosX.[s] <- 35.0f * toGoal
                      away.PosY.[s] <- 0.0f

                  home.PosX.[5] <- 10.0f
                  home.PosY.[5] <- 0.0f
                  home.PressCount.[5] <- 1
                  // Open support link at (16, 4).
                  home.PosX.[6] <- 16.0f
                  home.PosY.[6] <- 4.0f
                  home.LaneClear.[6] <- true
                  // Single presser closing from behind/flank at (8.5, -1.5) while carrier accelerates forward into open space.
                  home.VelX.[5] <- 4.5f
                  away.PosX.[4] <- 8.5f
                  away.PosY.[4] <- -1.5f

                  let combo = TeamAttack.tryArmCombination ctx world ClubSide.Home 5 100<subtick>
                  Expect.isSome combo "pressed carrier with clear support and open return pocket arms a combination"

                  match combo with
                  | Some c ->
                      Expect.equal c.Kind WallPass "armed combination is a 1-2 WallPass"
                      Expect.equal c.InitiatorSlot 5 "carrier is initiator"
                      Expect.equal c.RunnerSlot 5 "carrier is runner for 1-2 return"
                  | None -> ()

              testCase "Cover shadow curves the first defender toward the carrier's interior passing option"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  // Away carrier on the right wing at (10, 22); interior pivot at (10, 8).
                  MatchWorld.updateBall world (fun b ->
                      { b with
                          Position =
                              { b.Position with
                                  X = 10.0<meter>
                                  Y = 22.0<meter>
                                  Vx = 0.0<meterPerSecond>
                                  Vy = 0.0<meterPerSecond> } })

                  for s in MatchWorld.activeSlots world.Away.Frame do
                      world.Away.Frame.PosX.[s] <- -40.0f
                      world.Away.Frame.PosY.[s] <- 0.0f

                  world.Away.Frame.PosX.[5] <- 10.0f
                  world.Away.Frame.PosY.[5] <- 22.0f
                  world.Away.Frame.PosX.[6] <- 10.0f
                  world.Away.Frame.PosY.[6] <- 8.0f

                  let straight = TransitionGeometry.containPoint ctx world ClubSide.Home
                  let curved = TransitionGeometry.pressPoint ctx world ClubSide.Home
                  // Cover shadow shifts Y closer to the interior pivot (lower Y than straight goal-side).
                  Expect.isLessThan
                      (float curved.Y)
                      (float straight.Y + 0.5)
                      "cover shadow point stays on the interior side to screen the central pivot"

              testCase
                  "Pressing trigger detects touchline back-to-goal trap and back-line chain shifts across when fullback is drawn high"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  // Away carrier pinned on touchline (y = 28) facing their own goal (+X for Away attacking -X).
                  world.Away.Frame.PosX.[5] <- 5.0f
                  world.Away.Frame.PosY.[5] <- 28.0f
                  world.Away.Frame.BodyFacing.[5] <- 0.0f

                  MatchWorld.updateBall world (fun b ->
                      { b with
                          Control = BallControl.Controlled(ClubSide.Away, world.Away.RosterIds.[5])
                          Position =
                              { b.Position with
                                  X = 5.0<meter>
                                  Y = 28.0<meter> } })

                  let trig = TeamTransition.detectPressTrigger ctx world ClubSide.Home

                  Expect.equal
                      trig
                      TouchlineBackToGoal
                      "carrier facing own goal on touchline triggers TouchlineBackToGoal"

                  // Back-line chain shift: draw left fullback (slot 1) 12 m ahead of the back line on the left flank (Y = -22).
                  let frame = world.Home.Frame
                  let active = MatchWorld.activeSlots frame
                  frame.SlotRoles.[1] <- SlotRole.FullBack
                  frame.SlotRoles.[2] <- SlotRole.Defender
                  frame.SlotRoles.[3] <- SlotRole.Defender
                  frame.SlotRoles.[4] <- SlotRole.FullBack
                  let targets = Array.init frame.SlotCount (fun _ -> FPoint.ofXY -20.0 0.0)
                  targets.[1] <- FPoint.ofXY -20.0 -22.0
                  targets.[2] <- FPoint.ofXY -20.0 -6.0
                  targets.[3] <- FPoint.ofXY -20.0 6.0
                  targets.[4] <- FPoint.ofXY -20.0 22.0
                  frame.PosX.[1] <- -6.0f // 14 m ahead of -20 m back line
                  frame.PosY.[1] <- -22.0f

                  DefensiveShape.applyBackLineChainShift ctx.Config.Intelligence frame active 1.0 targets

                  Expect.isLessThan targets.[2].Y -10.0 "near centre-back shifts toward the vacated left flank"
                  Expect.isLessThan targets.[4].Y 15.0 "far fullback tucks inward toward the back post"

              testCase
                  "Cognitive archetypes distinguish player profiles and TeamEmergent diagnoses concrete tactical causes"
              <| fun _ ->
                  let baseP = ctx.HomeLineup.Profiles.[5]

                  let dribbler =
                      { baseP with
                          Dribbling = 92.0f
                          Agility = 90.0f
                          Flair = 90.0f
                          Passing = 60.0f
                          Finishing = 60.0f
                          Vision = 60.0f }

                  let poacher =
                      { baseP with
                          Finishing = 94.0f
                          Positioning = 92.0f
                          Anticipation = 90.0f
                          Dribbling = 58.0f
                          Passing = 58.0f
                          Vision = 58.0f }

                  let metronome =
                      { baseP with
                          Passing = 92.0f
                          Composure = 92.0f
                          Teamwork = 92.0f
                          Dribbling = 58.0f
                          Finishing = 58.0f
                          Vision = 62.0f }

                  Expect.equal
                      (PlayerDecision.archetypeOf dribbler)
                      PlayerDecision.DirectDribbler
                      "high dribbling/agility/flair -> DirectDribbler"

                  Expect.equal
                      (PlayerDecision.archetypeOf poacher)
                      PlayerDecision.Poacher
                      "high finishing/positioning -> Poacher"

                  Expect.equal
                      (PlayerDecision.archetypeOf metronome)
                      PlayerDecision.Metronome
                      "high passing/composure/teamwork -> Metronome"

                  // Causal tactical diagnosis: a spell of opponent shots against a high defensive line -> ExposedBehindLine,
                  // and the same spell of the side's own shots says nothing against its line.
                  let diagnosisAfter (shooting: World -> TeamWorld) =
                      let world = TestBuilders.minimalWorld ()

                      world.Home.Tactics <-
                          { world.Home.Tactics with
                              DefensiveLine = 50.0f }

                      let tick = 30 * int SimulationClock.minuteSubticks * 1<subtick>

                      world.State <-
                          { world.State with
                              Tick = tick
                              Clock = { world.State.Clock with Tick = tick } }

                      (shooting world).Stats.Shots <- 3
                      TeamEmergent.step sctx (Rng.ofSeed 7UL) world (buffer ()) |> ignore
                      // The away side counts its shots after the home side has read them, so the reading is one look behind.
                      TeamEmergent.step sctx (Rng.ofSeed 7UL) world (buffer ()) |> ignore
                      world.Home.Emergent.Diagnosis

                  Expect.equal
                      (diagnosisAfter _.Away)
                      ExposedBehindLine
                      "high line conceding 3 recent shots diagnoses ExposedBehindLine"

                  Expect.equal (diagnosisAfter _.Home) NoDiagnosis "its own shots do not expose its line"

              testCase
                  "Ideal-observer judgment degradation is near zero for elite decision-makers and rises with lower stats, pressure and fatigue"
              <| fun _ ->
                  let iCfg = ctx.Config.Intelligence
                  let baseP = ctx.HomeLineup.Profiles.[5]

                  let ideal =
                      { baseP with
                          DecisionMaking = 99.0f
                          Composure = 99.0f }

                  let degraded =
                      { baseP with
                          DecisionMaking = 42.0f
                          Composure = 40.0f }

                  let idealNoise = PlayerDecision.judgmentDegradation iCfg ideal 1.0 0
                  let pressedNoise = PlayerDecision.judgmentDegradation iCfg degraded 1.0 2
                  let tiredNoise = PlayerDecision.judgmentDegradation iCfg degraded 0.4 2

                  // Relative to the misreads it is compared with: the scale itself is tuned.
                  Expect.isLessThan
                      idealNoise
                      (pressedNoise / 50.0)
                      $"elite calm player should have near-zero noise, got {idealNoise:F4}"

                  Expect.isGreaterThan
                      pressedNoise
                      0.025
                      $"low-stat pressed player should misjudge options, got {pressedNoise:F4}"

                  Expect.isGreaterThan
                      tiredNoise
                      pressedNoise
                      "cognitive fatigue increases judgment degradation monotonically"

              testCase
                  "Pre-reception plans TurnIntoSpace or OneTouchLayoff for high-anticipation receivers and degrades to PlainTrap for low anticipation"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let home = world.Home.Frame
                  let away = world.Away.Frame

                  for s in MatchWorld.activeSlots away do
                      away.PosX.[s] <- -35.0f
                      away.PosY.[s] <- 0.0f

                  home.PosX.[5] <- 10.0f
                  home.PosY.[5] <- 0.0f
                  home.ScanFreshness.[5] <- 0.85f
                  home.Condition.[5] <- 1.0f

                  MatchWorld.updateBall world (fun b ->
                      { b with
                          Control = BallControl.Receiving(ClubSide.Home, world.Home.RosterIds.[5], 0<subtick>)
                          Position =
                              { b.Position with
                                  X = 4.0<meter>
                                  Y = 0.0<meter> } })

                  let eliteProfiles = Array.copy ctx.HomeLineup.Profiles

                  eliteProfiles.[5] <-
                      { eliteProfiles.[5] with
                          Anticipation = 90.0f
                          DecisionMaking = 88.0f
                          Composure = 88.0f }

                  let eliteCtx =
                      { ctx with
                          HomeLineup =
                              { ctx.HomeLineup with
                                  Profiles = eliteProfiles } }

                  let eliteSctx = { sctx with Ctx = eliteCtx }
                  PlayerPerception.step eliteSctx (Rng.ofSeed 2UL) world (buffer ()) |> ignore

                  Expect.equal
                      home.ReceptionPlan.[5]
                      ReceptionIntent.TurnIntoSpace
                      "unpressed high-anticipation receiver with open space ahead plans TurnIntoSpace"

                  // Place a presser right on slot 5 and a nearby open teammate at (16, 6) -> OneTouchLayoff.
                  away.PosX.[4] <- 11.5f
                  away.PosY.[4] <- 0.5f
                  home.PosX.[6] <- 16.0f
                  home.PosY.[6] <- 6.0f
                  PlayerPerception.step eliteSctx (Rng.ofSeed 3UL) world (buffer ()) |> ignore

                  Expect.equal
                      home.ReceptionPlan.[5]
                      ReceptionIntent.OneTouchLayoff
                      "pressed high-anticipation receiver with nearby open teammate plans OneTouchLayoff"

                  // Low-anticipation receiver degrades to PlainTrap.
                  let rawProfiles = Array.copy ctx.HomeLineup.Profiles

                  rawProfiles.[5] <-
                      { rawProfiles.[5] with
                          Anticipation = 30.0f
                          DecisionMaking = 35.0f
                          Composure = 35.0f }

                  let rawCtx =
                      { ctx with
                          HomeLineup =
                              { ctx.HomeLineup with
                                  Profiles = rawProfiles } }

                  PlayerPerception.step { sctx with Ctx = rawCtx } (Rng.ofSeed 4UL) world (buffer ())
                  |> ignore

                  Expect.equal
                      home.ReceptionPlan.[5]
                      ReceptionIntent.PlainTrap
                      "low-anticipation receiver degrades to PlainTrap"

              testCase
                  "Off-ball spatial value rewards escaping opponent cover shadow and decoy runs dragging markers from central lane"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let home = world.Home.Frame
                  let away = world.Away.Frame

                  for s in MatchWorld.activeSlots away do
                      away.PosX.[s] <- -35.0f
                      away.PosY.[s] <- 0.0f

                  // Carrier at (0, 0); opponent blocker at (8, 0) casting cover shadow over (16, 0).
                  home.PosX.[5] <- 0.0f
                  home.PosY.[5] <- 0.0f
                  home.PosX.[6] <- 16.0f
                  home.PosY.[6] <- 0.0f
                  away.PosX.[4] <- 8.0f
                  away.PosY.[4] <- 0.0f

                  let shadowedVal =
                      SpatialControl.offBallSpaceValue ctx world ClubSide.Home 6 0.0 0.0 16.0 0.0

                  let openPocketVal =
                      SpatialControl.offBallSpaceValue ctx world ClubSide.Home 6 0.0 0.0 16.0 8.0

                  Expect.isTrue
                      (SpatialControl.inCoverShadow away 0.0 0.0 16.0 0.0)
                      "opponent at (8,0) casts cover shadow over (16,0)"

                  Expect.isFalse
                      (SpatialControl.inCoverShadow away 0.0 0.0 16.0 8.0)
                      "open half-space pocket (16,8) is outside cover shadow"

                  Expect.isGreaterThan
                      openPocketVal
                      shadowedVal
                      $"open half-space ({openPocketVal:F3}) should outscore cover-shadowed spot ({shadowedVal:F3})"

                  // Decoy drag: marker tightly tracking slot 6 near carrier's corridor (5, 2) gets dragged wide to (5, 10).
                  home.PosX.[6] <- 5.0f
                  home.PosY.[6] <- 2.0f
                  away.PosX.[4] <- 5.5f
                  away.PosY.[4] <- 3.0f

                  let drag = SpatialControl.decoyDragValue away 8.0 0.0 0.0 5.0 2.0 10.0

                  Expect.isGreaterThan
                      drag
                      0.5
                      $"dragging marker wide from carrier lane should score high decoy value, got {drag:F3}"

              testCase
                  "Positional rotations swap overlapping fullback with covering midfielder and rest defense shadows stay-up forwards"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let frame = world.Home.Frame
                  let oppFrame = world.Away.Frame
                  let active = MatchWorld.activeSlots frame
                  let oppActive = MatchWorld.activeSlots oppFrame

                  // Setup overlapping FullBack (slot 1) ahead of CenterMid (slot 5) in attacking frame.
                  frame.SlotRoles.[1] <- SlotRole.FullBack
                  frame.SlotRoles.[2] <- SlotRole.Defender
                  frame.SlotRoles.[3] <- SlotRole.Defender
                  frame.SlotRoles.[5] <- SlotRole.CenterMid
                  let ownPos = Array.init frame.SlotCount (fun _ -> FPoint.ofXY 0.0 0.0)
                  let targets = Array.init frame.SlotCount (fun _ -> FPoint.ofXY 0.0 0.0)
                  ownPos.[1] <- FPoint.ofXY 22.0 -18.0
                  ownPos.[5] <- FPoint.ofXY 10.0 -12.0
                  targets.[1] <- FPoint.ofXY 5.0 -18.0
                  targets.[5] <- FPoint.ofXY 20.0 -10.0

                  let highTwProfiles =
                      ctx.HomeLineup.Profiles
                      |> Array.map (fun p ->
                          { p with
                              Teamwork = 88.0f
                              Positioning = 88.0f })

                  let rotCtx =
                      { ctx with
                          HomeLineup =
                              { ctx.HomeLineup with
                                  Profiles = highTwProfiles } }

                  TeamPosition.applyPositionalRotations rotCtx ClubSide.Home frame active ownPos targets

                  Expect.isGreaterThan targets.[1].X 15.0 "overlapping fullback takes higher forward target"
                  Expect.isLessThan targets.[5].X 12.0 "covering midfielder drops behind overlapping fullback"

                  // Rest defense: two opponent forwards stay up at X = -18 (in our half in attacking frame).
                  let oppPos = Array.init oppFrame.SlotCount (fun _ -> FPoint.ofXY 35.0 0.0)
                  oppPos.[9] <- FPoint.ofXY -18.0 -5.0
                  oppPos.[10] <- FPoint.ofXY -16.0 6.0
                  targets.[2] <- FPoint.ofXY 5.0 -4.0
                  targets.[3] <- FPoint.ofXY 5.0 5.0

                  TeamPosition.applyRestDefense
                      rotCtx
                      ClubSide.Home
                      world.Home
                      frame
                      active
                      oppFrame
                      oppActive
                      oppPos
                      targets

                  Expect.isLessThan targets.[2].X -15.0 "rest defender 1 holds goal-side of stay-up forward"
                  Expect.isLessThan targets.[3].X -14.0 "rest defender 2 holds goal-side of second stay-up forward"

              testCase
                  "On-pitch verbal callout from a high-leadership teammate cancels blind-side press while an isolated player stays blind-sided"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let home = world.Home.Frame
                  let away = world.Away.Frame

                  // Move all home players far away except carrier (5) and vocal teammate (6).
                  for s in MatchWorld.activeSlots home do
                      home.PosX.[s] <- -45.0f
                      home.PosY.[s] <- 0.0f

                  for s in MatchWorld.activeSlots away do
                      away.PosX.[s] <- 40.0f
                      away.PosY.[s] <- 0.0f

                  home.PosX.[5] <- 0.0f
                  home.PosY.[5] <- 0.0f
                  home.BodyFacing.[5] <- 0.0f
                  home.ScanFreshness.[5] <- 0.1f
                  // Opponent pressing from directly behind at (-2, 0).
                  away.PosX.[4] <- -2.0f
                  away.PosY.[4] <- 0.0f

                  MatchWorld.updateBall world (fun b ->
                      { b with
                          Control = BallControl.Controlled(ClubSide.Home, world.Home.RosterIds.[5])
                          Position =
                              { b.Position with
                                  X = 0.0<meter>
                                  Y = 0.0<meter> } })

                  // Isolated: teammate 6 far away -> BlindSidePress stays true, no callout.
                  PlayerPerception.step sctx (Rng.ofSeed 5UL) world (buffer ()) |> ignore
                  Expect.isTrue home.BlindSidePress.[5] "isolated carrier remains blind-side pressed"
                  Expect.isFalse home.CalloutActive.[5] "no callout when no vocal teammate is in range"

                  // Bring vocal captain (slot 6) within 10 m -> cancels BlindSidePress and sets CalloutActive.
                  home.PosX.[6] <- 8.0f
                  home.PosY.[6] <- 4.0f
                  home.ScanFreshness.[5] <- 0.1f
                  let leaderProfiles = Array.copy ctx.HomeLineup.Profiles

                  leaderProfiles.[6] <-
                      { leaderProfiles.[6] with
                          Teamwork = 85.0f
                          Personality =
                              { leaderProfiles.[6].Personality with
                                  Leadership = 0.90f } }

                  let leaderCtx =
                      { ctx with
                          HomeLineup =
                              { ctx.HomeLineup with
                                  Profiles = leaderProfiles } }

                  PlayerPerception.step { sctx with Ctx = leaderCtx } (Rng.ofSeed 6UL) world (buffer ())
                  |> ignore

                  Expect.isTrue home.CalloutActive.[5] "vocal teammate within CalloutRadius issues a callout"
                  Expect.isFalse home.BlindSidePress.[5] "callout cancels blind-side press on the carrier"

              testCase
                  "Modern sweeper keeper rushes out to sweep loose balls behind a high line when winning the arrival race and stays home when beaten"
              <| fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let home = world.Home.Frame
                  let away = world.Away.Frame

                  for s in MatchWorld.activeSlots away do
                      away.PosX.[s] <- 10.0f
                      away.PosY.[s] <- 0.0f

                  // Home GK at (-46, 0), loose ball at (-34, 0) — 12 m from GK, 44 m from nearest attacker -> GK sweeps!
                  home.PosX.[0] <- -46.0f
                  home.PosY.[0] <- 0.0f
                  world.Home.Emergent.DefenseLine <- -20.0f

                  MatchWorld.updateBall world (fun b ->
                      { b with
                          Control = BallControl.Free
                          Position =
                              { b.Position with
                                  X = -34.0<meter>
                                  Y = 0.0<meter> } })

                  let sweep = TeamPosition.sweeperTarget ctx world ClubSide.Home 0 true -1 -34.0 0.0

                  Expect.floatClose
                      Accuracy.medium
                      sweep.X
                      -34.0
                      "sweeper keeper rushes to (-34, 0) when winning arrival race"

                  // Now place an opponent attacker right at (-35, 0) — attacker beats GK -> GK holds his shot-stopping depth.
                  away.PosX.[9] <- -35.0f
                  away.PosY.[9] <- 0.0f
                  let hold = TeamPosition.sweeperTarget ctx world ClubSide.Home 0 true -1 -34.0 0.0
                  Expect.isLessThan hold.X -40.0 "keeper stays back to protect goal when beaten to the loose ball" ]
