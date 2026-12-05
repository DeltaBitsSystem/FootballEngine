namespace FootballEngine.Core.Tests.Stepper

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module FlowTests =

    let private ctx = TestBuilders.defaultCtx ()
    let private clock = SimulationClock.defaultClock

    let flowTests =
        testList
            "FootballEngine.Core.Stepper.FlowTests"
            [ testCase "Live stays Live and emits nothing" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let flow', events = Flow.tick clock ctx world 0<subtick> MatchFlow.Live

                  Expect.equal flow' MatchFlow.Live "still live"
                  Expect.isEmpty events "no events")

              testCase "GoalPause expiry awards kickoff to the conceding side" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let scorer = ctx.HomeLineup.Profiles.[9].Id

                  let flow', events =
                      Flow.tick
                          clock
                          ctx
                          world
                          0<subtick>
                          (MatchFlow.GoalPause(1<tickDelta>, ClubSide.Home, Some scorer))

                  match flow' with
                  | MatchFlow.GoalPause(0<tickDelta>, ClubSide.Home, Some s) -> Expect.equal s scorer "scorer kept"
                  | other -> failtestf "expected GoalPause(0), got %A" other

                  match events with
                  | [ { Data = EventData.SetPiece(SetPieceKind.KickOff, ClubSide.Away) } ] -> ()
                  | other -> failtestf "expected kickoff for Away, got %A" other)

              testCase "HalfTime expiry kicks off the second half for Away" (fun _ ->
                  let world = TestBuilders.minimalWorld ()

                  let flow', events =
                      Flow.tick clock ctx world 0<subtick> (MatchFlow.HalfTime(1<tickDelta>))

                  Expect.equal flow' (MatchFlow.HalfTime 0<tickDelta>) "half time expired"

                  match events with
                  | [ { Data = EventData.SetPiece(SetPieceKind.KickOff, ClubSide.Away) } ] -> ()
                  | other -> failtestf "expected kickoff Away, got %A" other)

              testCase "FullTimeReview expiry ends the match" (fun _ ->
                  let world = TestBuilders.minimalWorld ()

                  let flow', events =
                      Flow.tick clock ctx world 0<subtick> (MatchFlow.FullTimeReview(1<tickDelta>))

                  Expect.equal flow' MatchFlow.MatchEnded "match ended"
                  Expect.isEmpty events "no events")

              testCase "InjuryPause expiry drops the ball where it stands for the side that last touched it" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let toucher = ctx.AwayLineup.Profiles.[3].Id

                  MatchWorld.updateBall world (fun ball ->
                      { ball with
                          Position =
                              { ball.Position with
                                  X = 12.0<meter>
                                  Y = -6.0<meter> }
                          LastTouch = Some toucher })

                  let flow', events =
                      Flow.tick clock ctx world 0<subtick> (MatchFlow.InjuryPause(1<tickDelta>, ValueNone, ValueNone))

                  Expect.equal flow' (MatchFlow.InjuryPause(0<tickDelta>, ValueNone, ValueNone)) "injury pause expired"

                  match events with
                  | [ { Data = EventData.SetPieceAt(SetPieceKind.DroppedBall, ClubSide.Away, x, y) } ] ->
                      Expect.equal x 12.0<meter> "dropped where the ball stood"
                      Expect.equal y -6.0<meter> "dropped where the ball stood"
                  | other -> failtestf "expected a dropped ball for Away, got %A" other)

              testCase "VARReview counts down without emitting" (fun _ ->
                  let world = TestBuilders.minimalWorld ()

                  let flow', events =
                      Flow.tick clock ctx world 0<subtick> (MatchFlow.VARReview(1<tickDelta>, VARIncident.Offside))

                  match flow' with
                  | MatchFlow.VARReview(0<tickDelta>, VARIncident.Offside) -> ()
                  | other -> failtestf "expected VARReview(0), got %A" other

                  Expect.isEmpty events "no events") ]
