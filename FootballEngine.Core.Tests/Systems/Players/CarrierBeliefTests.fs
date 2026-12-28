namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// What a carrier reads before he chooses: the men in the way of a ball, what is at stake where he stands, the skill a
/// shot is struck with, how long the ball has been with him and which team-mates he can know about.
module CarrierBeliefTests =

    let private ctx = TestBuilders.defaultCtx ()
    let private e = ctx.Config.ExpectedValue

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private apply (world: World) (ev: MatchEvent) : unit = EventApply.apply ctx world ev

    /// A home ball 20 m out, in front of goal.
    let private threat guard =
        DecisionValue.threatAgainst e ClubSide.Home 32.5<meter> 0.0<meter> guard

    let private open': DecisionValue.Guard =
        { GoalSide = 1
          Nearest = 12.0
          Held = 0.0 }

    /// The ball the away keeper touched with his hands, as the contact system reports it.
    let private handled (keeper: PlayerId) : ContactRecord =
        let nobody =
            { Kind = ContactControlKind.UncontrolledBall
              Side = ValueNone
              Player = ValueNone }

        { Id = ContactId 1UL
          Actor = keeper
          ActorGeneration = 0
          Other = ValueNone
          OtherGeneration = ValueNone
          Action = ValueNone
          ActionKind = ValueNone
          Tick = 0<subtick>
          Fraction = 0.5
          PointX = 50.0<meter>
          PointY = 0.0<meter>
          PointZ = 0.5<meter>
          NormalX = -1.0
          NormalY = 0.0
          NormalZ = 0.0
          SurfaceA = ContactSurface.ContactHand
          SurfaceB = ContactSurface.ContactBall
          RelativeVelocityX = 18.0<meterPerSecond>
          RelativeVelocityY = 0.0<meterPerSecond>
          RelativeVelocityZ = 0.0<meterPerSecond>
          NormalImpulse = 1.0
          TangentialImpulse = 0.0
          SupportBefore = BodySupport.DoubleFootSupport
          SupportAfter = BodySupport.DoubleFootSupport
          BallTouched = true
          BallTouchOrder = ValueSome 1
          ControlBefore = nobody
          ControlAfter =
            { Kind = ContactControlKind.ReceivingBall
              Side = ValueSome ClubSide.Away
              Player = ValueSome keeper } }

    let tests =
        testList
            "CarrierBelief"
            [ testCase "the same spot is worth less the more men defend it" (fun _ ->
                  let free = threat open'
                  Expect.isLessThan (threat { open' with GoalSide = 9 }) free "nine men behind the ball"
                  Expect.isLessThan (threat { open' with Nearest = 1.0 }) free "a man on top of him")

              testCase "style and misjudgement weigh as much as what is at stake" (fun _ ->
                  let stake x =
                      DecisionValue.stake e ClubSide.Home x 0.0<meter>

                  Expect.isGreaterThan (stake 44.0<meter>) (5.0 * stake 0.0<meter>) "the box against the halfway line"

                  Expect.isGreaterThan
                      (stake -44.0<meter>)
                      (5.0 * stake 0.0<meter>)
                      "losing it in front of his own goal")

              testCase "a shot from range is struck with LongShots, one close in with Finishing" (fun _ ->
                  let poacher =
                      { ctx.HomeLineup.Profiles[9] with
                          Finishing = 90.0f
                          LongShots = 30.0f }

                  let skill = DecisionValue.shotSkill ctx.Config.Actions poacher
                  Expect.floatClose Accuracy.medium (skill 8.0) 90.0 "close in"
                  Expect.floatClose Accuracy.medium (skill 28.0) 30.0 "from range"
                  let between = skill 15.0
                  Expect.isTrue (between > 30.0 && between < 90.0) "a blend in between")

              testCase "a strike across or behind the body is the harder the further he is turned" (fun _ ->
                  let turned angle =
                      StrikeTechnique.turned ctx.Config.StrikeTechnique 0.0 angle

                  Expect.equal (turned 0.2) 0.0 "straight ahead costs nothing"
                  Expect.floatClose Accuracy.medium (turned System.Math.PI) 1.0 "straight behind costs all of it"
                  Expect.isLessThan (turned 1.8) (turned 2.6) "further round costs more"
                  Expect.floatClose Accuracy.medium (turned 2.0) (turned -2.0) "either way round alike")

              testCase "the ball is held from the holder's first touch until somebody else has it" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let holder, thief = ctx.HomeLineup.Profiles[5].Id, ctx.AwayLineup.Profiles[6].Id

                  let touch player seconds =
                      world.State <-
                          { world.State with
                              Tick = seconds * SimulationClock.defaultClock.SubTicksPerSecond * 1<subtick> }

                      MatchWorld.updateBall world (fun b -> { b with LastTouch = Some player })
                      MatchWorld.trackHolder world

                  touch holder 10
                  touch holder 12

                  Expect.floatClose
                      Accuracy.medium
                      (MatchWorld.heldFor world)
                      2.0
                      "his later touches do not restart it"

                  touch thief 13
                  Expect.floatClose Accuracy.medium (MatchWorld.heldFor world) 0.0 "the man who takes it starts anew")

              testCase "a shot the keeper caught stays in his hands" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let keeper = ctx.AwayLineup.Profiles[0].Id

                  let touchedAfter held =
                      MatchWorld.updateBall world (fun b ->
                          { b with
                              Control = BallControl.Controlled(ClubSide.Away, keeper)
                              GKHoldSince = held })

                      apply
                          world
                          { Tick = 0<subtick>
                            Data = EventData.PhysicalContact(handled keeper) }

                      world.State.Ball

                  let caught = touchedAfter (Some 0<subtick>)
                  Expect.equal caught.Control (BallControl.Controlled(ClubSide.Away, keeper)) "he still has it"
                  Expect.equal caught.GKHoldSince (Some 0<subtick>) "in his hands"
                  Expect.isNone (touchedAfter None).GKHoldSince "a ball he only touched is not held")

              testCase
                  "a man standing with the ball knows of team-mates to his side, not of one behind his back"
                  (fun _ ->
                      let sees x y =
                          let world = TestBuilders.minimalWorld ()
                          let frame = world.Home.Frame
                          let carrier = ctx.HomeLineup.Profiles[5].Id
                          frame.PosX[5] <- float32 x
                          frame.PosY[5] <- float32 y
                          // The receiver runs toward +X from the centre, so the carrier is seen or not from there.
                          frame.PosX[6] <- 0.0f
                          frame.PosY[6] <- 0.0f
                          frame.VelX[6] <- 6.0f
                          frame.VelY[6] <- 0.0f

                          MatchWorld.updateBall world (fun b ->
                              { b with
                                  Control = BallControl.Controlled(ClubSide.Home, carrier)
                                  LastTouch = Some carrier })

                          PlayerPerception.step sctx (Rng.ofSeed 42UL) world (buffer ()) |> ignore
                          frame.FaceCone[6]

                      Expect.isTrue (sees 10.0 0.0) "ahead of him"
                      Expect.isTrue (sees -4.0 10.0) "level with his shoulder"
                      Expect.isFalse (sees -10.0 0.0) "straight behind him")

              testCase "a man with the ball and room looks up, and a man under pressure does not" (fun _ ->
                  let freshness opponentX =
                      let world = TestBuilders.minimalWorld ()
                      let frame = world.Home.Frame
                      frame.PosX[5] <- 0.0f
                      frame.PosY[5] <- 0.0f
                      frame.ScanFreshness[5] <- 0.4f

                      for slot in MatchWorld.activeSlots world.Away.Frame do
                          world.Away.Frame.PosX[slot] <- 45.0f
                          world.Away.Frame.PosY[slot] <- 30.0f

                      world.Away.Frame.PosX[5] <- float32 opponentX
                      world.Away.Frame.PosY[5] <- 0.0f

                      MatchWorld.updateBall world (fun b ->
                          { b with
                              Control = BallControl.Controlled(ClubSide.Home, ctx.HomeLineup.Profiles[5].Id) })

                      PlayerPerception.step sctx (Rng.ofSeed 42UL) world (buffer ()) |> ignore
                      frame.ScanFreshness[5]

                  Expect.isGreaterThan (freshness 20.0) 0.4f "nobody near him"
                  Expect.isLessThan (freshness 1.5) 0.4f "a man on top of him")

              testCase "the threat map reads what the formula says, the same for both sides" (fun _ ->
                  for x in -51.3 .. 1.7..46.0 do
                      for y in -33.1 .. 1.3..33.1 do
                          let at side sign =
                              DecisionValue.threat e side (sign * x * 1.0<meter>) (y * 1.0<meter>)

                          let formula =
                              DecisionValue.threatFormula e ClubSide.Home (x * 1.0<meter>) (y * 1.0<meter>)

                          let home = at ClubSide.Home 1.0
                          Expect.isLessThan (abs (home - formula)) (0.01 * formula) $"home at {x}, {y}"
                          Expect.floatClose Accuracy.high (at ClubSide.Away -1.0) home $"away mirrored at {x}, {y}") ]
