namespace FootballEngine.Core.Tests.Systems.Players

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Own goals were a quarter of all goals: defenders were sent onto their own goal line by every "behind the ball"
/// target, and keepers passed to the nearest of them. These cases pin the three rules that keep the goal mouth clear.
module OwnGoalSafetyTests =

    let private ctx = TestBuilders.defaultCtx ()

    let private sctx =
        { Ctx = ctx
          Clock = SimulationClock.defaultClock }

    let private m (value: float) = value * 1.0<meter>

    let private emptyBuffer () =
        { Events = ResizeArray()
          Flags = { EventFlags.Bits = 0UL }
          Applied = ResizeArray() }

    let private overrun = ctx.Config.Actions.PassOwnGoalAreaOverrun
    let private lineOverrun = ctx.Config.Actions.PassOwnLineOverrun

    let private entersHome ox oy rx ry =
        MatchMath.passEntersOwnGoalArea ClubSide.Home (m ox) (m oy) (m rx) (m ry) overrun lineOverrun

    let private entersAway ox oy rx ry =
        MatchMath.passEntersOwnGoalArea ClubSide.Away (m ox) (m oy) (m rx) (m ry) overrun lineOverrun

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "%A" error

    /// Every player far from the action, so only the slots a case places matter.
    let private worldWithBallAt (side: ClubSide) (slot: int) (x: float) (y: float) =
        let world = TestBuilders.minimalWorld ()

        for team in [ ClubSide.Home; ClubSide.Away ] do
            let frame = (MatchWorld.team world team).Frame

            for s in MatchWorld.activeSlots frame do
                frame.PosX[s] <- if team = ClubSide.Home then 20.0f + float32 s else 40.0f
                frame.PosY[s] <- float32 (s * 3 - 15)
                frame.VelX[s] <- 0.0f
                frame.VelY[s] <- 0.0f
                frame.LaneClear[s] <- true
                frame.FaceCone[s] <- true

        let frame = (MatchWorld.team world side).Frame
        frame.PosX[slot] <- float32 x
        frame.PosY[slot] <- float32 y
        let carrier = (MatchWorld.lineup ctx side).Profiles[slot].Id

        world.State <-
            { world.State with
                Ball =
                    { TestBuilders.emptyBall with
                        Position =
                            { X = m x
                              Y = m y
                              Z = 0.0<meter>
                              Vx = 0.0<meterPerSecond>
                              Vy = 0.0<meterPerSecond>
                              Vz = 0.0<meterPerSecond> }
                        Control = BallControl.Controlled(side, carrier)
                        LastTouch = Some carrier } }

        world

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.OwnGoalSafetyTests"
            [ testCase "a pass whose path or miss runs into the passer's own goal area is recognised on both ends"
              <| fun _ ->
                  Expect.isTrue (entersHome -48.0 1.0 -51.5 -1.0) "keeper to a man on his line"
                  Expect.isTrue (entersHome -49.0 25.0 -49.0 -25.0) "across the six-yard box from flank to flank"
                  Expect.isTrue (entersHome -30.0 0.0 -40.0 0.0) "a back-pass a miss would roll into the area"
                  Expect.isFalse (entersHome -49.0 0.0 -40.0 -18.0) "the keeper playing out of his area"

                  Expect.isTrue (entersHome -51.0 -4.0 -50.0 2.0) "along the goal line to a man still inside the area"

                  Expect.isTrue (entersHome -25.0 25.0 -38.0 26.0) "a pass back a miss would roll behind for a corner"
                  Expect.isFalse (entersHome 0.0 0.0 -25.0 -5.0) "back to a centre-back well clear of the area"
                  Expect.isFalse (entersHome -40.0 30.0 -40.0 10.0) "square outside the box"
                  Expect.isTrue (entersAway 48.0 1.0 51.5 -1.0) "mirrored: keeper to a man on his line"
                  Expect.isFalse (entersAway 49.0 0.0 40.0 -18.0) "mirrored: the keeper playing out"
                  Expect.isFalse (entersAway -48.0 1.0 -51.5 -1.0) "the other side's goal area is not his own"

              testCase "a carrier near his own goal does not pass to a team-mate standing on the goal line"
              <| fun _ ->
                  let world = worldWithBallAt ClubSide.Home 4 -44.0 10.0
                  let frame = world.Home.Frame
                  frame.PosX[5] <- -51.5f
                  frame.PosY[5] <- 1.0f
                  frame.PosX[6] <- -38.0f
                  frame.PosY[6] <- 18.0f

                  let targets =
                      PlayerDecision.passOptionsFor ctx world ClubSide.Home 4
                      |> List.map (fun (_, _, target) -> int target)

                  Expect.contains targets 6 "the team-mate up the pitch is an option"
                  Expect.isFalse (List.contains 5 targets) "the team-mate on the goal line is not"

              testCase "a keeper distributes to an open team-mate, never to the nearest one beside his goal"
              <| fun _ ->
                  let world = worldWithBallAt ClubSide.Home 0 -49.0 0.0
                  let frame = world.Home.Frame
                  frame.PosX[3] <- -51.0f
                  frame.PosY[3] <- 5.0f
                  frame.PosX[4] <- -38.0f
                  frame.PosY[4] <- -16.0f

                  GK.distribute sctx (Rng.ofSeed 7UL) world (emptyBuffer ()) ClubSide.Home
                  |> ignore

                  match world.State.Ball.PendingStrike |> Option.map _.Trajectory with
                  | Some(TrajectoryIntent.Aimed(_, receiver, _)) ->
                      Expect.equal receiver ctx.HomeLineup.Profiles[4].Id "the full-back out wide receives it"
                  | other -> failtestf "the keeper did not pass: %A" other ]

    /// Full matches: the rules hold through real play, and the corpus they were found in stops producing own goals.
    let matchTests =
        testList
            "FootballEngine.Core.Systems.Players.OwnGoalSafetyMatchTests"
            [ testCase "in open play no outfield player is sent within the standoff of his own goal line"
              <| fun _ ->
                  let input =
                      { MatchId = 1UL
                        Context = ctx
                        Seed = 1UL
                        EffectiveConfig = EffectiveConfig.fromBalance ctx.Config |> unwrap
                        EngineVersion = "tests" }

                  let session =
                      MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

                  let standoff = float32 ctx.Config.Positioning.OwnGoalStandoff
                  let mutable checkedTargets = 0

                  while session.World.State.Flow <> MatchFlow.MatchEnded do
                      MatchSession.advanceTo (session.World.State.Tick + 20<subtick>) session
                      |> unwrap
                      |> ignore

                      let world = session.World

                      if world.State.Flow = MatchFlow.Live then
                          for side in [ ClubSide.Home; ClubSide.Away ] do
                              let frame = (MatchWorld.team world side).Frame
                              let ownGoal = float32 (MatchMath.ownGoalX side)
                              let dir = float32 (MatchMath.goalDirection side)

                              for slot in MatchWorld.activeSlots frame do
                                  let kind = frame.Intent.Kind[slot]

                                  let aimedAtBall =
                                      kind = IntentCode.None
                                      || kind = IntentCode.Press
                                      || kind = IntentCode.Contain
                                      || kind = IntentCode.Engage
                                      || kind = IntentCode.BallCarry
                                      || kind = IntentCode.ExecuteRun
                                      || kind = IntentCode.SetPieceRun

                                  if not aimedAtBall && not (MatchWorld.profileOf ctx side slot).IsGK then
                                      checkedTargets <- checkedTargets + 1
                                      let depth = dir * (frame.Intent.TargetX[slot] - ownGoal)

                                      if depth < standoff - 0.001f then
                                          failtestf
                                              "tick %d: %A slot %d intent %d sent %.2f m from its own goal line"
                                              world.State.Tick
                                              side
                                              slot
                                              kind
                                              depth

                  Expect.isGreaterThan checkedTargets 10000 "the whole match was sampled"

              testCase "own goals are rare across the corpus they were found in"
              <| fun _ ->
                  // Seeds 1-12 gave 7 own goals in 26 goals. Top leagues see about one goal in twenty-five go in off
                  // the defending side, and 120 held-out matches gave 18 in 388. Twelve matches cannot tell that rate
                  // from twice it, so the corpus is five times the one the defect was found in and the bound is a
                  // share of its goals: far above chance at the healthy rate, far below the quarter it caught.
                  let playOne seed =
                      let input =
                          { MatchId = seed
                            Context = ctx
                            Seed = seed
                            EffectiveConfig = EffectiveConfig.fromBalance ctx.Config |> unwrap
                            EngineVersion = "tests" }

                      let session =
                          MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

                      while session.World.State.Flow <> MatchFlow.MatchEnded do
                          MatchSession.advanceTo (session.World.State.Tick + 4000<subtick>) session
                          |> unwrap
                          |> ignore

                      let sideOf player =
                          if ctx.HomeLineup.Profiles |> Array.exists (fun p -> p.Id = player) then
                              Some ClubSide.Home
                          elif ctx.AwayLineup.Profiles |> Array.exists (fun p -> p.Id = player) then
                              Some ClubSide.Away
                          else
                              None

                      session.Events
                      |> Seq.choose (fun e ->
                          match e.Data with
                          | EventData.Goal(side, scorer, _, _) ->
                              Some(scorer |> Option.exists (fun p -> sideOf p = Some(MatchWorld.oppOf side)))
                          | _ -> None)
                      |> Array.ofSeq

                  let goals = [| 1UL .. 60UL |] |> Array.Parallel.collect playOne
                  let own = goals |> Array.filter id |> Array.length

                  Expect.isGreaterThan goals.Length 60 "the corpus still has goals to judge"

                  Expect.isLessThan (float own / float goals.Length) 0.10 $"{own} own goals in {goals.Length}" ]
