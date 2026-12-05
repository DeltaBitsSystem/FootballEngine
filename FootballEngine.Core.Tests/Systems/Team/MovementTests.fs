namespace FootballEngine.Core.Tests.Systems.Team

open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

module MovementTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    /// The home side's shape targets with the ball out wide in the opponents' half, under the given movement.
    let private targetsUnder (movement: Movement) =
        let world = TestBuilders.formationWorld ()
        world.State <- { world.State with Tick = 4<subtick> }
        let team = world.Home

        team.Tactics <-
            { team.Tactics with
                Movement = movement }

        team.Directive.Kind <- DirectiveKind.Attack
        team.Directive.SinceTick <- world.State.Tick - 1<subtick>

        let ballX = 20.0 * MatchMath.goalDirection ClubSide.Home

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = ballX * 1.0<meter>
                                Y = 22.0<meter> } } }

        TeamPosition.step sctx (Rng.ofSeed 42UL) world (buffer ()) |> ignore

        let distanceToBall slot =
            let dx = float team.Shape.TargetsX[slot] - ballX
            let dy = float team.Shape.TargetsY[slot] - 22.0
            sqrt (dx * dx + dy * dy)

        let slotsWhere predicate =
            ctx.HomeLineup.Profiles
            |> Array.indexed
            |> Array.filter (fun (_, p) -> predicate p.Role)
            |> Array.map fst

        let roamers = slotsWhere FieldEvaluator.roamsFreely
        let stayers = slotsWhere (fun role -> role = SlotRole.Defender)

        roamers |> Array.averageBy distanceToBall,
        stayers |> Array.map (fun s -> team.Shape.TargetsX[s], team.Shape.TargetsY[s])

    let tests =
        testList
            "Movement"
            [ test "a free anchor moves part of the way to the ball and stops short of it" {
                  let far = FieldEvaluator.freeAnchor 0.33 10.0 30.0 0.0 0.0 0.0
                  Expect.floatClose Accuracy.high far.X 9.9 "a third of 30 m"
                  Expect.floatClose Accuracy.high far.Y 0.0 "along the line to the ball"
                  let near = FieldEvaluator.freeAnchor 0.33 10.0 12.0 0.0 0.0 0.0
                  Expect.floatClose Accuracy.high near.X 2.0 "held 10 m off the ball"
                  let close = FieldEvaluator.freeAnchor 0.33 10.0 6.0 0.0 0.0 0.0
                  Expect.floatClose Accuracy.high close.X 0.0 "already inside the standoff: stays"
              }

              test "a free side supports the ball closer than a fixed one and keeps its centre-backs in place" {
                  let freeDistance, freeBacks = targetsUnder Movement.Free
                  let fixedDistance, fixedBacks = targetsUnder Movement.Fixed

                  Expect.isLessThan freeDistance (fixedDistance - 3.0) "midfield and attack crowd the ball's zone"
                  Expect.equal freeBacks fixedBacks "the rest defence does not move"
              } ]
