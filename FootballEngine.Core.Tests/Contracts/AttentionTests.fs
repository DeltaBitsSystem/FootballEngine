namespace FootballEngine.Core.Tests.Contracts

open FootballEngine

open System
open System.Numerics
open Expecto
open FootballEngine.Core.Match

module AttentionTests =
    let private config = BalanceConfig.defaultConfig.Gaze
    let private position = Vector2(0.0f, 0.0f)
    let private ball = Vector3(15.0f, 0.0f, 0.11f)

    let private look interest vision ball velocity (opponents: Vector2[]) actor tick =
        Attention.player
            config
            (PlayerId actor)
            (tick * 1<subtick>)
            interest
            vision
            position
            0.0f
            ball
            velocity
            (ReadOnlySpan opponents)

    /// Glances per second over ten minutes of a man, and how long each lasts in ticks.
    let private glances interest vision actor =
        let away =
            [| for tick in 0..23999 -> look interest vision ball Vector2.Zero [||] actor tick <> ball |]

        let starts =
            [ for i in 1 .. away.Length - 1 do
                  if away[i] && not away[i - 1] then
                      yield i ]

        let lengths =
            starts
            // One still under way at the end has no length yet.
            |> List.choose (fun start -> away[start..] |> Array.tryFindIndex not)

        float starts.Length / 600.0, lengths

    let tests =
        testList
            "Attention"
            [ testCase "a good midfielder about to receive looks round half a second in every one or two" (fun _ ->
                  for actor in [ 3; 17; 2041 ] do
                      let rate, lengths = glances Interest.TeamMate 0.9 actor
                      Expect.isGreaterThan rate 0.5 "scans per second"
                      Expect.isLessThan rate 0.85 "scans per second"

                      for length in lengths do
                          Expect.isGreaterThanOrEqual length (int config.GlanceShortest) "long enough to turn the head"
                          // Two glances of neighbouring windows may touch.
                          Expect.isLessThanOrEqual
                              length
                              (2 * int config.GlanceLongest)
                              "short enough to keep the ball")
              testCase "better eyes and a nearer chance of the ball look round more" (fun _ ->
                  let rate interest vision =
                      List.averageBy (fun actor -> fst (glances interest vision actor)) [ 1..12 ]

                  Expect.isGreaterThan (rate Interest.TeamMate 0.95) (1.4 * rate Interest.TeamMate 0.3) "vision shows"

                  Expect.isGreaterThan
                      (rate Interest.TeamMate 0.6)
                      (1.4 * rate Interest.Other 0.6)
                      "expecting the ball shows")
              testCase "nobody takes his eyes off a ball that is about to reach him" (fun _ ->
                  let near = Vector3(2.0f, 0.0f, 0.11f)

                  for actor in 1..20 do
                      for tick in 0..479 do
                          Expect.equal
                              (look Interest.TeamMate 0.9 near Vector2.Zero [||] actor tick)
                              near
                              "a ball at his feet"

                          // 15 m away at 30 m/s: half a second.
                          Expect.equal
                              (look Interest.TeamMate 0.9 ball (Vector2(-30.0f, 0.0f)) [||] actor tick)
                              ball
                              "a pass on its way")
              testCase "he checks the opponent behind him, not the one beside the ball" (fun _ ->
                  let behind = Vector2(-6.0f, 2.0f)
                  let ahead = Vector2(5.0f, 0.5f)

                  let targets =
                      [ for tick in 0..4799 do
                            let at = look Interest.TeamMate 0.9 ball Vector2.Zero [| ahead; behind |] 5 tick

                            if at <> ball then
                                yield Vector2(at.X, at.Y) ]

                  Expect.isNonEmpty targets "he looked round"
                  Expect.all targets ((=) behind) "always at the man he cannot see")
              testCase "the men of a side do not look round together" (fun _ ->
                  let looking tick =
                      Seq.sumBy
                          (fun actor ->
                              if look Interest.TeamMate 0.6 ball Vector2.Zero [||] actor tick <> ball then
                                  1
                              else
                                  0)
                          [ 1..11 ]

                  let counts = [| for tick in 0..4799 -> looking tick |]
                  Expect.isLessThan (Array.max counts) 9 "never the whole side at once"
                  Expect.isGreaterThan (Array.averageBy float counts) 1.0 "yet somebody nearly always") ]
