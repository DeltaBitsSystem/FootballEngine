namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module DecisionTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private memWith (passFail: float) (duelSuccess: float) (duelFail: float) (shot: float) : PlayerMemory =
        { LastTouchTick = 0<subtick>
          SuccessfulDuels = 0
          FailedDuels = 0
          PassesMade = 0
          PassesCompleted = 0
          ShotsTaken = 0
          Yellows = 0
          CriticalFlagged = false
          TimesBeaten = 0
          PassFailMod = passFail
          PassSuccessMod = 0.0
          DuelFailMod = duelFail
          DuelSuccessMod = duelSuccess
          ShotSuccessMod = shot
          StreakMod = 0.0
          LastMemoryDecayTick = 0<subtick>
          LastDuelOpponent = -1
          ConsecutiveDuelLosses = 0
          ConsecutiveDuelWins = 0 }

    let decisionTests =
        testList
            "FootballEngine.Core.Systems.Players.DecisionTests"
            [ testCase "failing pass streak raises the pass penalty" (fun _ ->
                  let clean = PlayerDecision.passMemoryPenalty ctx (memWith 0.0 0.0 0.0 0.0)
                  let failing = PlayerDecision.passMemoryPenalty ctx (memWith 1.4 0.0 0.0 0.0)

                  Expect.equal clean 0.0 "no streak -> no penalty"
                  Expect.isGreaterThan failing clean "a failing streak makes passes less attractive")

              testCase "duel success memory raises dribble appetite" (fun _ ->
                  let cold = PlayerDecision.duelMemoryBias ctx (memWith 0.0 0.0 1.2 0.0)
                  let hot = PlayerDecision.duelMemoryBias ctx (memWith 0.0 1.5 0.0 0.0)

                  Expect.isGreaterThan hot cold "duel confidence boosts dribbling")

              testCase "shot failures cool the shooter" (fun _ ->
                  let cold = PlayerDecision.shotMemoryBias ctx (memWith 0.0 0.0 0.0 -1.5)
                  let neutral = PlayerDecision.shotMemoryBias ctx (memWith 0.0 0.0 0.0 0.0)

                  Expect.equal neutral 0.0 "neutral shot memory has no bias"
                  Expect.isLessThan cold neutral "shot failures reduce shot utility")

              testCase "effective temperature drops when cognitively tired" (fun _ ->
                  let fresh = PlayerDecision.effectiveTemperature ctx.Config 1.0
                  let tired = PlayerDecision.effectiveTemperature ctx.Config 0.2

                  Expect.isLessThan tired fresh "fatigue freezes the softmax into conservative choices")

              testCase "a carrier with his back to goal believes far less in his shot" (fun _ ->
                  let believed (facing: float32) =
                      let world =
                          TestBuilders.minimalWorld ()
                          |> TestBuilders.worldWithBallAt 40.0<meter> 0.0<meter>

                      let frame = world.Home.Frame

                      let slot =
                          MatchWorld.activeSlots frame
                          |> Seq.filter (fun s ->
                              (MatchWorld.profileOf ctx ClubSide.Home s).Role <> SlotRole.Goalkeeper)
                          |> Seq.head

                      frame.PosX[slot] <- 40.0f
                      frame.PosY[slot] <- 0.0f
                      frame.BodyFacing[slot] <- facing

                      PlayerDecision.xGValue ctx world ClubSide.Home slot

                  // Home attacks +X: facing 0 looks at the goal 12.5 m away, facing pi turns the back to it. He can
                  // swivel and hit it, but the turn costs him the clean strike.
                  Expect.isLessThan
                      (believed System.MathF.PI)
                      (believed 0.0f / 2.0)
                      "a shot on the turn is believed at under half the same shot facing goal"

                  Expect.isLessThan (believed (System.MathF.PI / 2.0f)) (believed 0.0f) "side on costs some of it")

              testCase "a speculative shot below the chance floor is not an option" (fun _ ->
                  let shotFrom (x: float32) (y: float32) =
                      let world =
                          TestBuilders.minimalWorld ()
                          |> TestBuilders.worldWithBallAt (float x * 1.0<meter>) (float y * 1.0<meter>)

                      let frame = world.Home.Frame

                      let slot =
                          MatchWorld.activeSlots frame
                          |> Seq.filter (fun s ->
                              (MatchWorld.profileOf ctx ClubSide.Home s).Role <> SlotRole.Goalkeeper)
                          |> Seq.head

                      frame.PosX[slot] <- x
                      frame.PosY[slot] <- y

                      frame.BodyFacing[slot] <-
                          float32 (atan2 (-float y) (float (MatchMath.goalX ClubSide.Home) - float x))

                      let xg = PlayerDecision.xGValue ctx world ClubSide.Home slot
                      let inputs = PlayerDecision.decisionInputs ctx world ClubSide.Home slot 0<subtick>
                      xg, inputs.PlannerOptions |> Array.exists (fun (code, _, _) -> code = 2)

                  let floor = ctx.Config.ExpectedValue.ShotMinimumChance
                  let nearXg, nearShot = shotFrom 40.0f 0.0f
                  let wideXg, wideShot = shotFrom 50.0f 22.0f
                  let _, farShot = shotFrom 0.0f 8.0f

                  Expect.isGreaterThanOrEqual nearXg floor "a central shot from 12.5 m clears the floor"
                  Expect.isTrue nearShot "and is an option"
                  Expect.isLessThan wideXg floor "a shot from the byline 22 m wide is speculative"
                  Expect.isFalse wideShot "the carrier keeps the ball instead"
                  Expect.isFalse farShot "nobody shoots from the halfway line at a set keeper") ]
