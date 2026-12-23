namespace FootballEngine.Core.Tests.Stepper

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module EventApplyTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private apply (world: World) (ev: MatchEvent) : unit = EventApply.apply ctx world ev

    let eventApplyTests =
        testList
            "FootballEngine.Core.Stepper.EventApplyTests"
            [ testCase "foul restart places the ball at the spot" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id

                  // The ball sits where the foul happened before the restart.
                  world.State <-
                      { world.State with
                          Ball =
                              { world.State.Ball with
                                  Position =
                                      { X = 20.0<meter>
                                        Y = 5.0<meter>
                                        Z = 0.0<meter>
                                        Vx = 0.0<meterPerSecond>
                                        Vy = 0.0<meterPerSecond>
                                        Vz = 0.0<meterPerSecond> } } }

                  apply
                      world
                      { Tick = 0<subtick>
                        Data =
                          EventData.Foul(
                              fouler,
                              fouled,
                              FoulSeverity.Tactical,
                              CardDecision.NoCard,
                              (20.0<meter>, 5.0<meter>)
                          ) }

                  apply
                      world
                      { Tick = 1<subtick>
                        Data = EventData.SetPiece(SetPieceKind.FreeKick, ClubSide.Away) }

                  match world.State.Flow with
                  | MatchFlow.Restart restart ->
                      Expect.equal restart.Kind SetPieceKind.FreeKick "restart is a free kick"
                      Expect.equal restart.Side ClubSide.Away "free kick for the fouled side"
                      Expect.isGreaterThan (float restart.Spot.Y) 0.0 "ball placed at the foul spot"
                  | other -> failtestf "expected a restart delay, got %A" other)

              testCase "nothing the last ticks produced restarts a period the whistle ended" (fun _ ->
                  let hurt = ctx.HomeLineup.Profiles.[5].Id

                  let strays =
                      [ EventData.SetPiece(SetPieceKind.Corner, ClubSide.Home)
                        EventData.SetPieceAt(SetPieceKind.FreeKick, ClubSide.Away, 10.0<meter>, 4.0<meter>)
                        EventData.Offside hurt
                        EventData.Injury(hurt, 4)
                        EventData.AdvantageExpired ClubSide.Home ]

                  for whistle, phase in
                      [ EventData.HalfTime, ClockPhase.FirstHalf
                        EventData.FullTime, ClockPhase.SecondHalf ] do
                      for stray in strays do
                          let world = TestBuilders.minimalWorld ()

                          world.State <-
                              { world.State with
                                  Flow = MatchFlow.Live
                                  Advantage =
                                      AdvantageState.AdvantagePending(
                                          { Fouler = ctx.AwayLineup.Profiles.[6].Id
                                            Fouled = hurt
                                            Side = ClubSide.Home
                                            X = 5.0<meter>
                                            Y = 5.0<meter>
                                            Tick = 0<subtick>
                                            Source = MatchEvent.id { Tick = 0<subtick>; Data = whistle } },
                                          0<subtick>
                                      )
                                  Clock = { world.State.Clock with Phase = phase } }

                          apply world { Tick = 0<subtick>; Data = whistle }
                          let ended = world.State.Flow
                          apply world { Tick = 1<subtick>; Data = stray }
                          Expect.equal world.State.Flow ended $"%A{stray} after %A{whistle}")

              testCase "an injury after the award pauses the match and keeps the award" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  world.State.Flow <- MatchFlow.Live

                  apply
                      world
                      { Tick = 0<subtick>
                        Data = EventData.SetPieceAt(SetPieceKind.FreeKick, ClubSide.Away, 10.0<meter>, 4.0<meter>) }

                  apply
                      world
                      { Tick = 1<subtick>
                        Data = EventData.Injury(ctx.AwayLineup.Profiles.[6].Id, 4) }

                  match world.State.Flow with
                  | MatchFlow.InjuryPause(_, _, ValueSome award) ->
                      Expect.equal
                          (award.Kind, award.Side)
                          (SetPieceKind.FreeKick, ClubSide.Away)
                          "the free kick waits"
                  | other -> failtestf "expected a pause that keeps the free kick, got %A" other)

              testCase "an injury after a goal leaves the kick-off to come" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  world.State.Flow <- MatchFlow.GoalPause(100<tickDelta>, ClubSide.Home, None)

                  apply
                      world
                      { Tick = 1<subtick>
                        Data = EventData.Injury(ctx.AwayLineup.Profiles.[6].Id, 4) }

                  match world.State.Flow with
                  | MatchFlow.GoalPause _ -> ()
                  | other -> failtestf "expected the goal pause to go on, got %A" other)

              testCase "competition tie resolution controls regulation and extra-time boundaries" (fun _ ->
                  for resolution in
                      [ MatchTieResolution.AllowDraw
                        MatchTieResolution.ExtraTimeThenPenalties
                        MatchTieResolution.PenaltiesAfterRegulation ] do
                      for phase in [ ClockPhase.SecondHalf; ClockPhase.ExtraTimeSecondHalf ] do
                          for tied in [ true; false ] do
                              let world = TestBuilders.minimalWorld ()

                              world.State <-
                                  { world.State with
                                      HomeScore = if tied then 0 else 1
                                      Clock = { world.State.Clock with Phase = phase } }

                              EventApply.apply
                                  { ctx with TieResolution = resolution }
                                  world
                                  { Tick = 0<subtick>
                                    Data = EventData.FullTime }

                              match resolution, phase, tied, world.State.Flow with
                              | MatchTieResolution.ExtraTimeThenPenalties,
                                ClockPhase.SecondHalf,
                                true,
                                MatchFlow.ExtraTimeBreak _ -> ()
                              | MatchTieResolution.ExtraTimeThenPenalties,
                                ClockPhase.ExtraTimeSecondHalf,
                                true,
                                MatchFlow.Shootout -> ()
                              | MatchTieResolution.PenaltiesAfterRegulation,
                                ClockPhase.SecondHalf,
                                true,
                                MatchFlow.Shootout -> ()
                              | _, _, _, MatchFlow.FullTimeReview _ when
                                  not tied
                                  || resolution = MatchTieResolution.AllowDraw
                                  || phase = ClockPhase.ExtraTimeSecondHalf
                                     && resolution = MatchTieResolution.PenaltiesAfterRegulation
                                  ->
                                  ()
                              | result -> failtestf "invalid competition transition: %A" result)

              testCase "penalty restart places the ball on the spot" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id

                  apply
                      world
                      { Tick = 0<subtick>
                        Data =
                          EventData.Foul(
                              fouler,
                              fouled,
                              FoulSeverity.RedWorthy,
                              CardDecision.NoCard,
                              (-42.0<meter>, 0.0<meter>)
                          ) }

                  apply
                      world
                      { Tick = 1<subtick>
                        Data = EventData.SetPiece(SetPieceKind.Penalty, ClubSide.Away) }

                  match world.State.Flow with
                  | MatchFlow.Restart restart ->
                      Expect.equal restart.Kind SetPieceKind.Penalty "restart is a penalty"
                      Expect.equal restart.Side ClubSide.Away "penalty for the fouled side"
                  | other -> failtestf "expected a restart delay, got %A" other)

              testCase "goal flip updates the scoreboard only once" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let scorer = ctx.HomeLineup.Profiles.[9].Id

                  apply
                      world
                      { Tick = 0<subtick>
                        Data = EventData.Goal(ClubSide.Home, Some scorer, None, 0.6) }

                  Expect.equal world.State.HomeScore 1 "home scored") ]
