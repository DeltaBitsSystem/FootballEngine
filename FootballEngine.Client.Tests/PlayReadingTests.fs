module FootballEngine.Client.Tests.PlayReadingTests

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Client.Match3D

// The play reading draws only what the published events say, in the order they happened, and never what has not
// happened yet at the frame being drawn. Home players are 1..49, away players 100 and up.

let private second = 40

let private at (seconds: float) data =
    { Tick = int (seconds * float second) * 1<subtick>
      Data = data }

let private isHome (PlayerId id) =
    if id <= 0 then None else Some(id < 100)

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

let private possession seconds side player =
    at seconds (EventData.Possession(side, PlayerId player))

let private attack seconds side episode change =
    at seconds (EventData.CollectiveAttack(side, episode, change))

let private viewAt (seconds: float) events =
    PlayReading.view isHome events (seconds * float second)

let private build =
    [ possession 10.0 ClubSide.Home 4
      pass 11.0 4 8 -30.0 -10.0
      pass 13.0 8 10 -10.0 5.0
      pass 15.0 10 9 5.0 25.0 ]

let tests =
    testList
        "PlayReading"
        [ test "the passes of the move are numbered in the order they were played" {
              let view = viewAt 16.0 build
              Expect.equal view.MoveHome (Some true) "home has the ball"
              Expect.equal (view.Passes |> List.map _.Order) [ 1; 2; 3 ] "three passes, in order"
              Expect.equal (view.Passes |> List.map _.FromX) [ -30.0; -10.0; 5.0 ] "each arrow starts at its passer"
          }

          test "a frame never shows events that happen after it" {
              let view = viewAt 12.0 build
              Expect.equal view.Passes.Length 1 "only the pass at 11 s has happened by 12 s"
          }

          test "the move restarts when the other side wins the ball" {
              let events =
                  build @ [ possession 16.0 ClubSide.Away 104; pass 17.0 104 109 20.0 0.0 ]

              let view = viewAt 18.0 events
              Expect.equal view.MoveHome (Some false) "away has the ball"
              Expect.equal (view.Passes |> List.map _.FromX) [ 20.0 ] "only the away pass belongs to the new move"
          }

          test "a header of the other side breaks the move without giving it the ball" {
              let header =
                  at
                      16.0
                      (EventData.FootContact(
                          PlayerId 105,
                          ContactFoot.Right,
                          FootTouchKind.Kick StrikeKind.Header,
                          20.0<meter>,
                          0.0<meter>,
                          2.0<meter>
                      ))

              let view = viewAt 17.0 (build @ [ header ])
              Expect.isEmpty view.Passes "the home move ended at the away header"
          }

          test "a pattern follows its stages, and a goal completes it even if the episode is closed as deviated" {
              let events =
                  build
                  @ [ attack 12.0 ClubSide.Home 3UL (AttackChange.Started ThirdMan)
                      attack 14.0 ClubSide.Home 3UL (AttackChange.Advanced(Connected, EventId 1UL))
                      at 16.0 (EventData.Goal(ClubSide.Home, Some(PlayerId 9), None, 0.3))
                      attack 16.0 ClubSide.Home 3UL (AttackChange.Ended(Deviated, 0.0, None)) ]

              match (viewAt 14.5 events).Pattern, (viewAt 16.5 events).Pattern with
              | Some connected, Some scored ->
                  Expect.equal connected.Stage Connected "connected at 14 s"
                  Expect.equal connected.Ended None "still running before the goal"
                  Expect.equal scored.Ended (Some Completed) "the goal is the outcome, not the deviation after it"
              | a, b -> failtestf "expected a pattern at both times, got %A and %A" a b
          }

          test "a pass shows from the strike, before the engine reports its arrival" {
              let strike =
                  at
                      16.0
                      (EventData.FootContact(
                          PlayerId 9,
                          ContactFoot.Right,
                          FootTouchKind.Kick StrikeKind.Pass,
                          25.0<meter>,
                          3.0<meter>,
                          0.1<meter>
                      ))

              let events = build @ [ strike ]

              match (viewAt 16.5 events).Flight with
              | Some flight ->
                  Expect.equal flight.Passer (PlayerId 9) "the passer is the striker"
                  Expect.equal (flight.FromX, flight.FromY) (25.0, 3.0) "from where the ball was struck"
                  Expect.isTrue flight.Home "the home side's pass"
              | None -> failtest "a struck pass is on screen before it arrives"

              Expect.isNone (viewAt 15.9 events).Flight "nothing before the strike"

              let arrived = events @ [ pass 17.0 9 11 25.0 40.0 ]
              Expect.isNone (viewAt 17.5 arrived).Flight "the arrival replaces the flight"
              Expect.equal (viewAt 17.5 arrived).Passes.Length 4 "and becomes the fourth pass"

              let intercepted = events @ [ possession 17.0 ClubSide.Away 104 ]
              Expect.isNone (viewAt 17.5 intercepted).Flight "an interception ends the flight"
              Expect.isNone (viewAt 21.0 events).Flight "a strike never reported leaves the screen"
          }

          test "each pass names its passer and receiver so the overlay can follow them" {
              let view = viewAt 16.0 build

              Expect.equal
                  (view.Passes |> List.map (fun p -> p.Passer, p.Receiver))
                  [ PlayerId 4, Some(PlayerId 8)
                    PlayerId 8, Some(PlayerId 10)
                    PlayerId 10, Some(PlayerId 9) ]
                  "who played it to whom, in order"
          }

          test "a pressing decision names its presser and leaves the screen once it is over" {
              let events =
                  [ at 20.0 (EventData.DefensiveTransition(ClubSide.Away, EventId 9UL, TransitionChange.Lost))
                    at
                        20.2
                        (EventData.DefensiveTransition(
                            ClubSide.Away,
                            EventId 9UL,
                            TransitionChange.ModeSelected(Counterpress, LocalAdvantage)
                        ))
                    at
                        20.3
                        (EventData.DefensiveTransition(
                            ClubSide.Away,
                            EventId 9UL,
                            TransitionChange.Handoff(Some(PlayerId 107), Some(PlayerId 103))
                        ))
                    at
                        23.0
                        (EventData.DefensiveTransition(ClubSide.Away, EventId 9UL, TransitionChange.Finished Recovered)) ]

              match (viewAt 21.0 events).Transition with
              | Some pressing ->
                  Expect.equal pressing.Mode Counterpress "away chose to counterpress"
                  Expect.equal pressing.Reason (Some LocalAdvantage) "because it had numbers near the ball"
                  Expect.equal pressing.Presser (Some(PlayerId 107)) "107 presses"
                  Expect.equal pressing.Cover (Some(PlayerId 103)) "103 covers"
              | None -> failtest "the counterpress should be on screen at 21 s"

              Expect.isSome (viewAt 24.0 events).Transition "the recovery lingers to be read"
              Expect.isNone (viewAt 30.0 events).Transition "and is gone a few seconds later"
          } ]
