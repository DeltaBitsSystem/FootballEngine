namespace FootballEngine.Core.Tests.Systems.Players

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// A player decides with what he has seen. Each case builds the smallest pitch in which knowing the exact positions
/// would give another answer.
module MentalMapTests =

    let private withReader rating (ctx: MatchContext) =
        let reader =
            { ctx.HomeLineup.Profiles.[5] with
                Vision = rating
                Anticipation = rating }

        { ctx with
            HomeLineup =
                { ctx.HomeLineup with
                    Profiles = ctx.HomeLineup.Profiles |> Array.updateAt 5 reader } }

    let private systemOf ctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private buffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private place (frame: TeamFrame) slot x y =
        frame.PosX.[slot] <- x
        frame.PosY.[slot] <- y

    /// Home 5 on the ball at the centre looking at the goal it attacks, everyone else far from the play.
    let private scene ctx =
        let world = TestBuilders.formationWorld ()
        let toGoal = float32 (MatchMath.goalDirection ClubSide.Home)

        for slot in 0..10 do
            place world.Home.Frame slot (-40.0f * toGoal) (float32 slot * 3.0f - 15.0f)
            place world.Away.Frame slot (45.0f * toGoal) (float32 slot * 3.0f - 15.0f)

        place world.Home.Frame 5 0.0f 0.0f
        world.Home.Frame.BodyFacing.[5] <- if toGoal > 0.0f then 0.0f else float32 System.Math.PI

        MatchWorld.updateBall world (fun ball ->
            { ball with
                Control = BallControl.Controlled(ClubSide.Home, (MatchWorld.profileOf ctx ClubSide.Home 5).Id)
                Position =
                    { ball.Position with
                        X = 0.0<meter>
                        Y = 0.0<meter> } })

        world, toGoal

    let private look ctx (world: World) (tick: int) =
        world.State <-
            { world.State with
                Tick = tick * 1<subtick> }

        PlayerPerception.step (systemOf ctx) (Rng.ofSeed 1UL) world (buffer ())
        |> ignore

    /// Metres between where away 4 stands and where home 5 believes him.
    let private misplaced ctx (world: World) =
        let believed =
            PlayerMentalMap.believedWorld ctx world ClubSide.Home 5 world.State.Tick

        MatchMath.distF32
            world.Away.Frame.PosX.[4]
            world.Away.Frame.PosY.[4]
            believed.Away.Frame.PosX.[4]
            believed.Away.Frame.PosY.[4]

    /// Mean error over many separate looks at a man 25 m ahead.
    let private meanError ctx condition =
        List.average
            [ for sight in 1..60 do
                  let world, toGoal = scene ctx
                  world.Home.Frame.Condition.[5] <- condition
                  place world.Away.Frame 4 (25.0f * toGoal) 0.0f
                  look ctx world (sight * int ctx.Config.Perception.ErrorHold)
                  misplaced ctx world ]

    let private targets options =
        options
        |> List.choose (fun (_, code, target: float) -> if code = 1 then Some(int target) else None)

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.MentalMap"
            [ testCase "a poor reader misplaces a man he can see by more than an elite one"
              <| fun _ ->
                  let elite = meanError (withReader 92.0f (TestBuilders.formationCtx ())) 1.0f
                  let poor = meanError (withReader 45.0f (TestBuilders.formationCtx ())) 1.0f
                  Expect.isLessThan elite 0.5 "the best readers know where a man 25 m away is"
                  Expect.isGreaterThan poor (elite * 2.0) $"poor {poor:F2} m against elite {elite:F2} m"

              testCase "the same player misplaces the same man by more once his legs are gone"
              <| fun _ ->
                  let ctx = withReader 80.0f (TestBuilders.formationCtx ())
                  let fresh = meanError ctx 1.0f
                  let spent = meanError ctx 0.5f
                  Expect.isGreaterThan spent (fresh * 1.3) $"spent {spent:F2} m against fresh {fresh:F2} m"

              testCase "a man who moves behind his back is believed where he was until the next look round"
              <| fun _ ->
                  let ctx = withReader 92.0f (TestBuilders.formationCtx ())
                  let world, toGoal = scene ctx
                  place world.Away.Frame 4 (-20.0f * toGoal) 0.0f
                  look ctx world 1000
                  Expect.isLessThan (misplaced ctx world) 1.0 "the first look round finds him"

                  place world.Away.Frame 4 (-8.0f * toGoal) 0.0f
                  look ctx world 1008
                  Expect.isGreaterThan (misplaced ctx world) 10.0 "unseen, he has not moved for the carrier"

                  look ctx world (1000 + 3 * int ctx.Config.Perception.ScanPeriodPoor)
                  Expect.isLessThan (misplaced ctx world) 1.0 "the next look round finds him again"

              testCase "pressure, tiredness and poor reading each put off the next look round"
              <| fun _ ->
                  let period = PlayerMentalMap.scanPeriod BalanceConfig.defaultConfig.Perception
                  let best = period 1.0 1.0 0.0
                  Expect.isGreaterThan (period 0.0 1.0 0.0) best "a poor reader looks round less often"
                  Expect.isGreaterThan (period 1.0 0.6 0.0) best "a spent one too"
                  Expect.isGreaterThan (period 1.0 1.0 1.0) best "and one with a man on him"

              testCase "a passer offers the lane a rival has closed unseen, and the pass is recorded as a misreading"
              <| fun _ ->
                  let ctx = withReader 60.0f (TestBuilders.formationCtx ())
                  let world, toGoal = scene ctx
                  // The receiver stands behind the carrier, where the rival slips into the lane after the first look.
                  place world.Home.Frame 6 (-9.0f * toGoal) 0.0f
                  world.Home.Frame.BodyFacing.[6] <- world.Home.Frame.BodyFacing.[5]
                  look ctx world 1000
                  world.Home.Frame.ScanFreshness.[5] <- 1.0f
                  place world.Away.Frame 4 (-5.0f * toGoal) 0.0f
                  world.Home.Frame.LaneClear.[6] <- true

                  Expect.contains
                      (targets (PlayerDecision.passOptionsFor ctx world ClubSide.Home 5))
                      6
                      "unseen, the rival does not close the lane"

                  let instant =
                      { ctx with
                          Config =
                              { ctx.Config with
                                  Planner =
                                      { ctx.Config.Planner with
                                          DeliberationTime = 0<subtick> }
                                  // He tries every option now and then, so the record is judged and not his taste.
                                  ExpectedValue =
                                      { ctx.Config.ExpectedValue with
                                          Temperature = 1.0 } } }

                  let misreadings () =
                      let record = buffer ()

                      for seed in 1UL .. 40UL do
                          world.Home.Proposals.Clear()
                          PlayerDecision.step (systemOf instant) (Rng.ofSeed seed) world record |> ignore

                      record.Events
                      |> Seq.filter (fun event ->
                          match event.Data with
                          | EventData.Misread(ClubSide.Home, _, opponent, _) ->
                              opponent = (MatchWorld.profileOf ctx ClubSide.Away 4).Id
                          | _ -> false)
                      |> Seq.length

                  Expect.isGreaterThan (misreadings ()) 0 "the pass through him is on the record"

                  // Seen, the same rival in the same place closes the lane and nothing is misread.
                  world.Home.Frame.BodyFacing.[5] <- if toGoal > 0.0f then float32 System.Math.PI else 0.0f
                  look ctx world 1008

                  Expect.isFalse
                      (targets (PlayerDecision.passOptionsFor ctx world ClubSide.Home 5)
                       |> List.contains 6)
                      "seen, he does"

                  Expect.equal (misreadings ()) 0 "and there is nothing to misread" ]
