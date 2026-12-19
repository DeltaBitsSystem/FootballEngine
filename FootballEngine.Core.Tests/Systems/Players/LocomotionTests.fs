namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module LocomotionTests =

    let private movement = (TestBuilders.defaultCtx ()).Config.Movement
    let private contact = (TestBuilders.defaultCtx ()).Config.Contact

    let private status profile speed push =
        let struct (offset, baseEdge, reach) = Balance.ofBody contact profile speed push

        if offset >= reach then "falls"
        elif offset >= baseEdge then "steps"
        else "stands"

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.LocomotionTests"
            [ testCase "the time to cover a distance inverts the distance covered" (fun _ ->
                  for top in [ 7.0; 8.5; 10.0 ] do
                      for tau in [ 0.6; 1.0; 1.6 ] do
                          for start in [ 0.0; 3.0; 7.0 ] do
                              for distance in [ 0.5; 2.0; 10.0; 40.0 ] do
                                  let t = Locomotion.timeToCover top tau start distance

                                  Expect.floatClose
                                      { absolute = 0.02; relative = 1e-4 }
                                      (Locomotion.distanceFrom top tau start t)
                                      distance
                                      $"top {top} tau {tau} from {start} over {distance} m")
              testCase
                  "from rest the run is the sprint curve: an average man covers 10 m in about two seconds"
                  (fun _ ->
                      let top = float movement.SprintSpeed
                      let tau = float movement.SprintTau
                      let t10 = Locomotion.timeToCover top tau 0.0 10.0
                      Expect.isGreaterThan t10 1.7 "not a teleport"
                      Expect.isLessThan t10 2.3 "not a stroll"

                      Expect.floatClose
                          Accuracy.high
                          (Locomotion.distanceFromRest top tau t10)
                          10.0
                          "same curve from rest")
              testCase "pace raises the top and agility shortens the run's time constant" (fun _ ->
                  let profile = TestBuilders.makeProfile 1 SlotRole.Striker

                  let quick =
                      { profile with
                          Pace = 90.0f
                          Agility = 90.0f }

                  let slow =
                      { profile with
                          Pace = 30.0f
                          Agility = 30.0f }

                  Expect.isGreaterThan
                      (Locomotion.topSpeed movement quick)
                      (Locomotion.topSpeed movement slow)
                      "the quick man is faster at the top"

                  Expect.isLessThan
                      (Locomotion.tau movement quick)
                      (Locomotion.tau movement slow)
                      "and gets there sooner")
              testCase "a wet pitch holds the studs less than a dry one" (fun _ ->
                  let dry =
                      { MatchEnvironment.neutral with
                          Moisture = 0.0 }

                  let wet =
                      { MatchEnvironment.neutral with
                          Moisture = 1.0 }

                  Expect.isLessThan
                      (Locomotion.grip movement (MatchEnvironment.grip wet))
                      (Locomotion.grip movement (MatchEnvironment.grip dry))
                      "the wet pitch brakes and turns him less")
              testCase
                  "a standing average man takes a small push, steps for a firm one and goes over a hard one"
                  (fun _ ->
                      let profile =
                          { TestBuilders.makeProfile 1 SlotRole.Striker with
                              Agility = 60.0f
                              Morphology = PhysicalMorphology.ofStature 1.8f 75.0f ContactFoot.Right }

                      Expect.equal (status profile 0.0 1.5) "stands" "a brush"
                      Expect.equal (status profile 0.0 3.5) "steps" "a firm shove"
                      Expect.equal (status profile 0.0 7.0) "falls" "a hard charge")
              testCase "a runner on one foot goes over from a push a standing man would take" (fun _ ->
                  let profile = TestBuilders.makeProfile 1 SlotRole.Striker
                  Expect.equal (status profile 0.0 2.0) "stands" "standing square"
                  Expect.equal (status profile 7.0 2.0) "steps" "at a sprint")
              testCase
                  "agility lengthens the catching step and a lower centre of mass carries a push less far"
                  (fun _ ->
                      let profile = TestBuilders.makeProfile 1 SlotRole.Striker

                      let reachOf p =
                          let struct (_, _, reach) = Balance.ofBody contact p 0.0 1.0
                          reach

                      let offsetOf p =
                          let struct (offset, _, _) = Balance.ofBody contact p 0.0 3.0
                          offset

                      Expect.isGreaterThan
                          (reachOf { profile with Agility = 90.0f })
                          (reachOf { profile with Agility = 30.0f })
                          "the agile man catches himself further out"

                      Expect.isLessThan
                          (offsetOf
                              { profile with
                                  Morphology = PhysicalMorphology.ofStature 1.68f 70.0f ContactFoot.Right })
                          (offsetOf
                              { profile with
                                  Morphology = PhysicalMorphology.ofStature 1.95f 85.0f ContactFoot.Right })
                          "the same push carries a short man's centre of mass less far") ]
