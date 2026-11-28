namespace FootballEngine.Core.Tests.Systems.Referee

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module FoulsTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private foulEvent (fouler: PlayerId) (fouled: PlayerId) (fx: float<meter>) (fy: float<meter>) : MatchEvent =
        { Tick = 0<subtick>
          Data = EventData.Foul(fouler, fouled, FoulSeverity.Tactical, CardDecision.NoCard, (fx, fy)) }

    let private runFoul (world: World) (ev: MatchEvent) : EventBuffer =
        let buf = buffer ()
        buf.Applied.Add ev
        RefereeFouls.step sctx (Rng.ofSeed 42UL) world buf |> ignore
        buf

    /// Share of `trials` fouls of `severity` at midfield that draw a yellow for the fouler, given his prior yellows.
    let private bookingRate (severity: FoulSeverity) (priorYellows: int) (trials: int) : float =
        let fouler = ctx.HomeLineup.Profiles.[5].Id
        let fouled = ctx.AwayLineup.Profiles.[6].Id

        let booked =
            [ 1..trials ]
            |> List.filter (fun seed ->
                let world = TestBuilders.minimalWorld ()
                world.Home.Memory.[5].Yellows <- priorYellows
                let buf = buffer ()

                buf.Applied.Add
                    { Tick = 0<subtick>
                      Data = EventData.Foul(fouler, fouled, severity, CardDecision.NoCard, (30.0<meter>, 10.0<meter>)) }

                RefereeFouls.step sctx (Rng.ofSeed (uint64 seed)) world buf |> ignore

                buf.Events
                |> Seq.exists (fun ev -> ev.Data = EventData.Card(fouler, CardColor.Yellow)))
            |> List.length

        float booked / float trials

    let foulsTests =
        testList
            "FootballEngine.Core.Systems.Referee.FoulsTests"
            [ testCase "foul inside the box awards a penalty" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  // Home attacks +X; Away attacks -X. A Home foul on an Away
                  // player inside Away's box (near X = -52.5) is a penalty.
                  let foulX = -42.5<meter>
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id

                  // A yellow-worthy contact is always given; a minor or tactical one is a matter of the referee's
                  // judgement (BoxContactAwardChance), so this case uses the certain severity.
                  let buf =
                      runFoul
                          world
                          { Tick = 0<subtick>
                            Data =
                              EventData.Foul(
                                  fouler,
                                  fouled,
                                  FoulSeverity.YellowWorthy,
                                  CardDecision.NoCard,
                                  (foulX, 0.0<meter>)
                              ) }

                  Expect.exists
                      buf.Events
                      (fun ev ->
                          match ev.Data with
                          | EventData.SetPieceAt(SetPieceKind.Penalty, ClubSide.Away, x, y) ->
                              x = foulX && y = 0.0<meter>
                          | _ -> false)
                      "a box foul on the away side is a penalty for away")

              testCase "foul outside the box awards a free kick" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  let fx = 30.0<meter> // midfield, no box, no promising attack.
                  let fy = 10.0<meter>
                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id

                  let buf = runFoul world (foulEvent fouler fouled fx fy)

                  Expect.exists
                      buf.Events
                      (fun ev ->
                          match ev.Data with
                          | EventData.SetPieceAt(SetPieceKind.FreeKick, ClubSide.Away, x, y) -> x = fx && y = fy
                          | _ -> false)
                      "a midfield foul is a free kick")

              testCase "advantage plays on when the fouled team is advancing" (fun _ ->
                  let world = TestBuilders.minimalWorld ()
                  // Away attacks -X. An Away teammate is 10 m ahead of the foul
                  // spot, so the fouled team keeps playing (no set piece).
                  world.Away.Frame.PosX.[7] <- -40.0f
                  world.Away.Frame.PosY.[7] <- 0.0f

                  let fouler = ctx.HomeLineup.Profiles.[5].Id
                  let fouled = ctx.AwayLineup.Profiles.[6].Id

                  let buf = runFoul world (foulEvent fouler fouled -30.0<meter> 0.0<meter>)

                  Expect.isFalse
                      (buf.Events
                       |> Seq.exists (fun ev ->
                           match ev.Data with
                           | EventData.SetPiece _ -> true
                           | _ -> false))
                      "advantage means no set piece")

              // Regression: second cautions sent off ~2.2 players a match because a booked player was booked again as
              // readily as a clean one.
              testCase "a booked player gets the benefit of the doubt a clean one does not" (fun _ ->
                  let referee = ctx.Config.Referee
                  let clean = bookingRate FoulSeverity.YellowWorthy 0 600
                  let booked = bookingRate FoulSeverity.YellowWorthy 1 600

                  Expect.isGreaterThan clean 0.75 "a reckless foul by a clean player is a caution"

                  Expect.isLessThan
                      booked
                      (clean * referee.BookedRecklessLeniency + 0.06)
                      "the same foul by a booked player is let go most of the time"

                  Expect.isGreaterThan booked 0.0 "a booked player can still be sent off for a reckless foul") ]
