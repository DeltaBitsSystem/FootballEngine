namespace FootballEngine.Core.Tests.Systems

open FootballEngine

open Expecto
open FootballEngine.Core.Match

/// The goal catalogue reads each goal back as the move that produced it. A move must start where the opponents last
/// held the ball, count only the scoring side, and rank a built move above a penalty.
module GoalCatalogTests =

    let private second = 40<subtick>

    let private at (seconds: int) data =
        { Tick = seconds * second; Data = data }

    // Home players are 1..49, away players 100 and up, as in the test lineups. Home attacks +X.
    let private sideOf (PlayerId id) =
        if id <= 0 then None
        elif id < 100 then Some ClubSide.Home
        else Some ClubSide.Away

    let private catalog events = GoalCatalog.ofEvents sideOf events

    let private pass seconds passer receiver (fx: float) (tx: float) =
        at
            seconds
            (EventData.Pass(
                PlayerId passer,
                Some(PlayerId receiver),
                abs (tx - fx) * 1.0<meter>,
                0.8,
                true,
                fx * 1.0<meter>,
                0.0<meter>,
                tx * 1.0<meter>,
                0.0<meter>
            ))

    let private shot seconds player (x: float) xG =
        at
            seconds
            (EventData.Shot(
                PlayerId player,
                ShotResult.OnTarget false,
                xG,
                24.0<meterPerSecond>,
                x * 1.0<meter>,
                0.0<meter>
            ))

    let private goal seconds side scorer assist xG =
        at seconds (EventData.Goal(side, Some(PlayerId scorer), assist |> Option.map PlayerId, xG))

    let private kick seconds player kind (x: float) =
        at
            seconds
            (EventData.FootContact(
                PlayerId player,
                ContactFoot.Right,
                FootTouchKind.Kick kind,
                x * 1.0<meter>,
                0.0<meter>,
                0.1<meter>
            ))

    let private possession seconds side player =
        at seconds (EventData.Possession(side, PlayerId player))

    let private penaltyAward seconds side taker =
        at
            seconds
            (EventData.RestartPlanned
                { Id = RestartId 1UL
                  Cause = RestartCause.MatchStart
                  Kind = SetPieceKind.Penalty
                  Side = side
                  Spot = { X = 41.5<meter>; Y = 0.0<meter> }
                  Executor = PlayerId taker
                  Targets = [||]
                  Action = RestartAction.RestartPass(PlayerId taker)
                  AwardTick = seconds * second })

    // Away holds the ball, home cuts out a pass deep in its own half and scores four passes later.
    let private counter =
        [ possession 10 ClubSide.Away 101
          pass 11 101 102 20.0 -25.0
          at 12 (EventData.Interception(PlayerId 4, PlayerId 101))
          possession 12 ClubSide.Home 4
          pass 13 4 8 -30.0 -5.0
          pass 14 8 10 -5.0 15.0
          pass 16 10 9 15.0 30.0
          pass 17 9 11 30.0 38.0
          shot 18 11 40.0 0.18
          goal 18 ClubSide.Home 11 None 0.18 ]

    let private penalty =
        [ possession 40 ClubSide.Away 101
          penaltyAward 42 ClubSide.Home 9
          shot 44 9 41.5 0.76
          goal 44 ClubSide.Home 9 None 0.76 ]

    let tests =
        testList
            "GoalCatalog"
            [ test "a counter after an interception starts at the interception and counts the four passes" {
                  match catalog counter with
                  | [ move ] ->
                      Expect.equal move.Origin Intercepted "the move began with the home interception"
                      Expect.equal move.MoveStart (12 * second) "the move starts when home won the ball"
                      Expect.equal move.Passes 4 "only the four home passes count; the away pass came before"
                      Expect.equal move.Players 5 "4, 8, 10, 9 and the scorer 11"
                      Expect.floatClose Accuracy.high move.StartDistance 82.5 "the first home pass left from x = -30"
                      Expect.floatClose Accuracy.high move.ShotDistance 12.5 "the shot was struck at x = 40"
                  | moves -> failtestf "expected one goal, got %A" moves
              }

              test "a pass of the opponents in the move does not count for the scoring side" {
                  let withAwayPass = counter |> List.insertAt 6 (pass 15 103 104 10.0 0.0)

                  match catalog withAwayPass with
                  | [ move ] -> Expect.equal move.Passes 4 "the away pass is not part of the home move"
                  | moves -> failtestf "expected one goal, got %A" moves
              }

              test "an opponent spell in the middle restarts the move" {
                  let interrupted =
                      counter
                      |> List.insertAt 6 (possession 16 ClubSide.Away 105)
                      |> List.insertAt 7 (possession 16 ClubSide.Home 10)

                  match catalog interrupted with
                  | [ move ] ->
                      Expect.equal move.MoveStart (16 * second) "the move restarts when home regained at 16 s"
                      Expect.equal move.Passes 2 "only the passes after the second regain count"
                  | moves -> failtestf "expected one goal, got %A" moves
              }

              test "a penalty is a restart move and ranks below the counter" {
                  match catalog (counter @ penalty) with
                  | [ built; spot ] ->
                      Expect.equal spot.Origin (FromRestart SetPieceKind.Penalty) "the second goal came from the spot"
                      Expect.equal spot.Passes 0 "nobody passed before the penalty"

                      Expect.isGreaterThan
                          built.Interest
                          spot.Interest
                          "a counter with four passes is a better clip than a penalty"
                  | moves -> failtestf "expected two goals, got %A" moves
              }

              test "a collective pattern counts once it connects inside the move, not while only preparing" {
                  let started =
                      at 9 (EventData.CollectiveAttack(ClubSide.Home, 7UL, AttackChange.Started ThirdMan))

                  let preparing =
                      at
                          14
                          (EventData.CollectiveAttack(ClubSide.Home, 7UL, AttackChange.Advanced(Preparing, EventId 1UL)))

                  let connected =
                      at
                          16
                          (EventData.CollectiveAttack(ClubSide.Home, 7UL, AttackChange.Advanced(Connected, EventId 2UL)))

                  let onlyPreparing = started :: (counter |> List.insertAt 7 preparing)
                  let connecting = started :: (counter |> List.insertAt 7 connected)

                  match catalog onlyPreparing, catalog connecting with
                  | [ prepared ], [ joined ] ->
                      Expect.isEmpty prepared.Patterns "a pattern still preparing did not shape the goal"
                      Expect.equal joined.Patterns [ ThirdMan ] "the third-man pattern connected inside the move"
                      Expect.isGreaterThan joined.Interest prepared.Interest "a connected pattern raises the ranking"
                  | a, b -> failtestf "expected one goal each, got %A and %A" a b
              }

              test "an away goal is measured toward the goal away attacks" {
                  let away =
                      [ possession 5 ClubSide.Home 3
                        at 6 (EventData.Tackle(PlayerId 104, PlayerId 3))
                        pass 7 104 109 -20.0 -35.0
                        shot 8 109 -38.0 0.3
                        goal 8 ClubSide.Away 109 (Some 104) 0.3 ]

                  match catalog away with
                  | [ move ] ->
                      Expect.equal move.Origin Tackled "the away side won the ball in a tackle"
                      Expect.floatClose Accuracy.high move.StartDistance 32.5 "away attacks the goal at x = -52.5"
                      Expect.floatClose Accuracy.high move.ShotDistance 14.5 "shot from x = -38"
                  | moves -> failtestf "expected one goal, got %A" moves
              }
              test "a header of the opponents breaks the move even though they never held the ball" {
                  let headedAway = counter |> List.insertAt 6 (kick 15 106 StrikeKind.Header 10.0)

                  match catalog headedAway with
                  | [ move ] ->
                      Expect.equal move.MoveStart (16 * second) "the move restarts after the away header"
                      Expect.equal move.Passes 2 "only the passes after the header count"
                  | moves -> failtestf "expected one goal, got %A" moves
              }

              test "the strike is the scorer's last kick, and a cross that drifts in ranks below a finish" {
                  let finished = counter |> List.insertAt 8 (kick 18 11 StrikeKind.Shot 30.0)
                  let drifted = counter |> List.insertAt 8 (kick 18 11 StrikeKind.Cross 30.0)

                  match catalog finished, catalog drifted with
                  | [ shotGoal ], [ crossGoal ] ->
                      Expect.floatClose Accuracy.high shotGoal.ShotDistance 22.5 "struck at x = 30, not where it ended"
                      Expect.equal shotGoal.Finish (Some StrikeKind.Shot) "the last kick was a shot"
                      Expect.equal crossGoal.Finish (Some StrikeKind.Cross) "the last kick was a cross"
                      Expect.isGreaterThan shotGoal.Interest crossGoal.Interest "a finish beats a cross that went in"
                  | a, b -> failtestf "expected one goal each, got %A and %A" a b
              }

              test "the assist is the last completed pass to the scorer when the goal names none" {
                  match catalog counter with
                  | [ move ] -> Expect.equal move.Assist (Some(PlayerId 9)) "9 passed to the scorer 11"
                  | moves -> failtestf "expected one goal, got %A" moves
              } ]
