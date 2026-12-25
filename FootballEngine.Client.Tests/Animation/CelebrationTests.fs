module FootballEngine.Client.Tests.Animation.CelebrationTests

open System
open Expecto
open FootballEngine
open FootballEngine.Client.Animation

let private config = Celebration.defaultConfig
let private players = [ 1..22 ]

let private mood player goal share seconds speed away =
    Celebration.mood config (PlayerId player) goal share seconds speed away

let private weight mood =
    match mood with
    | ValueSome mood -> mood.Then.Weight + mood.First.Weight
    | ValueNone -> 0.0f

let private shown mood =
    match mood with
    | ValueSome mood ->
        Celebration.clips[if mood.First.Weight >= mood.Then.Weight then
                              mood.First.Clip
                          else
                              mood.Then.Clip]
    | ValueNone -> ""

[<Tests>]
let tests =
    testList
        "FootballEngine.Client.Celebration"
        [ test "the default settings are valid and hops that overlap are not" {
              Expect.isTrue (Celebration.validate config) "the defaults hold"

              Expect.isFalse
                  (Celebration.validate { config with JumpSpeed = 4.0f })
                  "a hop has to land before the next one starts"
          }

          test "the side that scored cheers and the other one does not" {
              for player in players do
                  for share, family in [ Scored, "cheer"; SideScored, "cheer"; Conceded, "lament" ] do
                      let taken = mood player 900 share 4.0f 0.0f 30.0f
                      Expect.stringStarts (shown taken) family $"player {player}, {share}"
                      Expect.isGreaterThan (weight taken) 0.99f "and by then he shows it fully"
          }

          test "nobody reacts at the instant of the goal and everybody is done when play goes back" {
              for player in players do
                  for share in [ Scored; SideScored; Conceded ] do
                      Expect.equal (weight (mood player 900 share 0.1f 0.0f 30.0f)) 0.0f "not yet"
                      Expect.equal (weight (mood player 900 share 13.0f 0.0f 30.0f)) 0.0f "no longer"
          }

          test "team-mates react at their own moment and not all alike" {
              let early =
                  players
                  |> List.map (fun player -> weight (mood player 900 SideScored 0.6f 0.0f 30.0f))

              Expect.isGreaterThan (List.max early - List.min early) 0.4f "some are ahead of others"

              let gestures =
                  players
                  |> List.map (fun player -> shown (mood player 900 Conceded 2.0f 0.0f 30.0f))

              Expect.isGreaterThanOrEqual (gestures |> List.distinct |> List.length) 4 "the beaten side is not one man"
          }

          test "a gesture never jumps from one instant to the next, whatever his pace" {
              for player in players do
                  for share in [ Scored; SideScored; Conceded ] do
                      for tick in 0..600 do
                          let at offset =
                              let seconds = (float32 tick + offset) / 40.0f
                              weight (mood player 900 share seconds (3.0f * MathF.Sin seconds ** 2.0f) 30.0f)

                          Expect.isLessThan (abs (at 1.0f - at 0.0f)) 0.12f $"player {player}, {share}, tick {tick}"
          }

          test "the huddle jumps together, only near the scorer, and comes back to the grass between hops" {
              let lift goal player away seconds =
                  match mood player goal SideScored seconds 0.0f away with
                  | ValueSome mood -> mood.Lift
                  | ValueNone -> 0.0f

              let times = [ for tick in 0..400 -> float32 tick / 40.0f ]
              let jumps goal = times |> List.map (lift goal 1 1.0f)
              let jumping = [ 1..60 ] |> List.filter (fun goal -> List.max (jumps goal) > 0.0f)

              Expect.isGreaterThan jumping.Length 20 "many goals are jumped about"
              Expect.isLessThan jumping.Length 50 "and some are not"

              for goal in jumping do
                  let heights = jumps goal
                  Expect.isLessThan (List.max heights) 0.2f "small hops"

                  Expect.sequenceEqual
                      (times |> List.map (lift goal 9 1.0f))
                      heights
                      "two men in one huddle leave the ground as one"

                  Expect.equal (times |> List.map (lift goal 1 10.0f) |> List.max) 0.0f "a man far from it stays down"

                  let landed =
                      heights |> List.pairwise |> List.filter (fun (a, b) -> a > 0.0f && b = 0.0f)

                  Expect.isGreaterThan landed.Length 3 "each hop ends on the grass"
          } ]
