namespace FootballEngine.Core.Tests.Contracts

open Expecto
open FootballEngine
open FootballEngine.Core.Match

/// The believed chance of a shot reads the goal the shooter can see, so a tight angle is believed as poor as a long
/// range. Read by distance alone, a run along the byline looked like a run straight at goal.
module ShotBeliefTests =
    let private e = BalanceConfig.defaultConfig.ExpectedValue
    let private goal = float (MatchMath.goalX ClubSide.Home)
    let private at (fromGoal: float) (y: float) = goal - fromGoal, y

    let private angle (x, y) =
        MatchMath.goalAngle ClubSide.Home (x * 1.0<meter>) (y * 1.0<meter>)

    let private range (x, y) = sqrt ((x - goal) ** 2.0 + y ** 2.0)

    let private chance spot =
        MatchMath.xGFrom e (angle spot) (range spot) 60.0 1.0

    let tests =
        testList
            "ShotBelief"
            [ testCase "the goal angle is the angle between the posts" (fun _ ->
                  let half = float Pitch.GoalHalfWidth
                  Expect.floatClose Accuracy.high (angle (at 11.0 0.0)) (2.0 * atan (half / 11.0)) "in front of goal"

                  Expect.floatClose
                      Accuracy.high
                      (angle (at 11.0 5.0))
                      (angle (at 11.0 -5.0))
                      "either side of the goal alike"

                  // Level with the goal line, outside the post, a shooter sees none of the mouth.
                  Expect.isLessThan (angle (at 0.0 10.0)) 1e-9 "nothing from the byline")

              testCase "a tight angle is believed as poor as a long shot" (fun _ ->
                  let byline = at 2.0 8.0
                  let inFront = at 8.3 0.0
                  let distance (x, y) = sqrt ((x - goal) ** 2.0 + y ** 2.0)

                  Expect.isLessThan
                      (abs (distance byline - distance inFront))
                      0.1
                      "both shots are from the same distance"

                  Expect.isLessThan (chance byline) (chance inFront / 2.0) "the byline shot is believed far worse"
                  Expect.isLessThan (chance (at 20.0 0.0)) (chance (at 11.0 0.0)) "and range still costs")

              testCase "the believed chance rises with the angle" (fun _ ->
                  let chances =
                      [ for d in [ 30.0; 25.0; 20.0; 16.0; 11.0; 6.0 ] -> chance (at d 0.0) ]

                  Expect.isAscending chances "closer in front of goal is always believed better") ]
