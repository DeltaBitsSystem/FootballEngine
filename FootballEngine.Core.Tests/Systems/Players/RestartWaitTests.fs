namespace FootballEngine.Core.Tests.Systems.Players

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Players waiting at their marks for a corner, free kick or throw-in shuffle around them instead of standing frozen
/// until the kick.
module RestartWaitTests =

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let private session (seed: uint64) (sway: float<meter>) =
        let defaults = TestBuilders.defaultCtx ()

        let balance =
            { defaults.Config with
                Movement =
                    { defaults.Config.Movement with
                        SetPieceIdleSway = sway } }

        let input =
            { MatchId = seed
              Context = { defaults with Config = balance }
              Seed = seed
              EffectiveConfig = EffectiveConfig.fromBalance balance |> unwrap
              EngineVersion = "tests" }

        MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

    let private dist (ax: float) (ay: float) (bx: float) (by: float) =
        sqrt ((ax - bx) ** 2.0 + (ay - by) ** 2.0)

    /// Share of one-second samples in which a player already at his mark, waiting for an open-play restart, moved.
    let private movingShare (seed: uint64) (sway: float<meter>) =
        let session = session seed sway
        let ctx = session.Input.Context
        let limit = 30 * 60 * 40 * 1<subtick>
        let mutable previous: Map<PlayerId, float * float> = Map.empty
        let mutable samples = 0
        let mutable moving = 0

        while session.World.State.Tick < limit
              && session.World.State.Flow <> MatchFlow.MatchEnded do
            match session.World.State.Flow with
            | MatchFlow.Restart { Plan = Some plan; Phase = phase } when
                (phase = RestartPhase.Positioning || phase = RestartPhase.Authorized)
                && (plan.Kind = SetPieceKind.Corner
                    || plan.Kind = SetPieceKind.FreeKick
                    || plan.Kind = SetPieceKind.IndirectFreeKick
                    || plan.Kind = SetPieceKind.ThrowIn)
                ->
                let mutable now = Map.empty

                for target in plan.Targets do
                    if target.Player <> plan.Executor then
                        match MatchWorld.slotOf ctx target.Side target.Player with
                        | ValueSome slot ->
                            let frame = (MatchWorld.team session.World target.Side).Frame
                            let x = float (MatchWorld.posX frame slot)
                            let y = float (MatchWorld.posY frame slot)

                            if dist x y (float target.Position.X) (float target.Position.Y) < 1.2 then
                                now <- now.Add(target.Player, (x, y))

                                match previous.TryFind target.Player with
                                | Some(px, py) ->
                                    samples <- samples + 1

                                    if dist x y px py > 0.05 then
                                        moving <- moving + 1
                                | None -> ()
                        | ValueNone -> ()

                previous <- now
            | _ -> previous <- Map.empty

            MatchSession.advanceTo (session.World.State.Tick + 40<subtick>) session
            |> unwrap
            |> ignore

        samples, float moving / float (max 1 samples)

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.RestartWaitTests"
            [ testCase "players waiting at their marks keep moving, and stand still without the sway" (fun _ ->
                  let defaults = (TestBuilders.defaultCtx ()).Config.Movement.SetPieceIdleSway
                  let samples, swaying = movingShare 9UL defaults
                  let _, still = movingShare 9UL 0.0<meter>

                  Expect.isGreaterThan samples 50 "enough waiting samples to judge"

                  Expect.isGreaterThan
                      swaying
                      (still + 0.2)
                      $"waiting players move in {swaying:P0} of seconds with the sway, {still:P0} without") ]
