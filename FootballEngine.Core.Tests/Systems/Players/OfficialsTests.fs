namespace FootballEngine.Core.Tests.Systems.Players

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// The officials are on the pitch, not markers: they run there at a referee's pace, the assistants hold the offside
/// line from their own touchline and half, and the referee drops the ball himself (Law 8.2).
module OfficialsTests =

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let private sessionWith (seed: uint64) (injuryChance: float) (referee: RefereeConfig -> RefereeConfig) =
        let defaults = TestBuilders.defaultCtx ()

        let balance =
            { defaults.Config with
                Contact =
                    { defaults.Config.Contact with
                        FallInjuryPerEnergy = injuryChance }
                Referee = referee defaults.Config.Referee }

        let input =
            { MatchId = seed
              // Seven on each bench, so the injured player is always replaced and play restarts with the drop.
              Context =
                { defaults with
                    Config = balance
                    HomeLineup = TestBuilders.makeLineup 0 18
                    AwayLineup = TestBuilders.makeLineup 100 18 }
              Seed = seed
              EffectiveConfig = EffectiveConfig.fromBalance balance |> unwrap
              EngineVersion = "tests" }

        MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

    let private session seed injuryChance = sessionWith seed injuryChance id

    let private step (session: MatchSession) =
        MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session
        |> unwrap
        |> ignore

    let private officials (world: World) =
        [ "referee", world.Officials.Referee
          "near assistant", world.Officials.NearAssistant
          "far assistant", world.Officials.FarAssistant ]

    /// Plays the seeds in turn until one reaches a dropped ball. A dropped ball needs a fair fall against an opponent,
    /// which a given seed may not produce in a whole match; the law under test is what happens once there is one.
    let private dropCase (make: uint64 -> MatchSession) =
        let limit = 90 * 60 * 40 * 1<subtick>

        let dropping (session: MatchSession) =
            match session.World.State.Flow with
            | MatchFlow.Restart restart when restart.Kind = SetPieceKind.DroppedBall -> Some restart
            | _ -> None

        let found =
            [ 9UL; 26UL; 41UL ]
            |> List.tryPick (fun seed ->
                let session = make seed

                while (dropping session).IsNone && session.World.State.Tick < limit do
                    step session

                dropping session |> Option.map (fun restart -> session, restart))

        match found with
        | None -> failtest "no dropped ball in a whole match of any seed with a certain injury on every fair fall"
        | Some(session, first) ->
            let ctx = session.Input.Context
            let height = float ctx.Config.SetPiece.DroppedBallReleaseHeight
            let referee = ctx.Config.Referee
            let dt = 1.0 / float SimulationClock.defaultClock.SubTicksPerSecond
            let mutable authorizedAt = None
            let mutable heldTicks = 0
            let mutable liftedTo = 0.0
            let mutable lastHeight = height
            let mutable touched = false
            let mutable touchedBeforeContact = false
            let mutable contact = false
            let mutable seen = session.Events.Count
            let mutable previous = Some first.Phase

            while not contact && session.World.State.Tick < limit do
                step session

                // Events reach the session when they are applied, a tick after they are emitted.
                for index = seen to session.Events.Count - 1 do
                    match session.Events[index].Data with
                    | EventData.RestartContact(_, _, SetPieceKind.DroppedBall) ->
                        contact <- true
                        touchedBeforeContact <- touched
                    | _ -> ()

                seen <- session.Events.Count

                match dropping session with
                | Some restart when restart.Phase = RestartPhase.Positioning ->
                    heldTicks <- heldTicks + 1
                    let z = float session.World.State.Ball.Position.Z

                    Expect.isTrue
                        (z >= liftedTo - 1e-9 && z <= height + 1e-9)
                        "the ball lies or is lifted toward the release height until the drop, never falls"

                    if z > 0.0 then
                        let struct (x, y) = OfficialStand.drop ctx session.World restart
                        let at = session.World.Officials.Referee
                        let gap = sqrt ((x - float at.X) ** 2.0 + (y - float at.Y) ** 2.0)

                        Expect.isLessThanOrEqual
                            gap
                            (float referee.RefereeDropTolerance + float referee.OfficialRunSpeed * dt)
                            "only the referee standing at it lifts the ball"

                    liftedTo <- z
                | Some restart when restart.Phase = RestartPhase.Authorized ->
                    if previous = Some RestartPhase.Positioning then
                        authorizedAt <- Some session.World.State.Tick
                        // The release can be given on the tick the lift reaches the height, after the last held tick.
                        let lift = float ctx.Config.SetPiece.DroppedBallLiftSpeed * dt

                        Expect.isGreaterThanOrEqual
                            (liftedTo + lift)
                            (height - 1e-9)
                            "he released it from his hands at the release height"

                        let struct (x, y) = OfficialStand.drop ctx session.World restart
                        let at = session.World.Officials.Referee
                        let gap = sqrt ((x - float at.X) ** 2.0 + (y - float at.Y) ** 2.0)

                        // He was at the stand when the release was given; since then he has had one tick
                        // to follow the receiver's last step.
                        Expect.isLessThanOrEqual
                            gap
                            (float referee.RefereeDropTolerance + float referee.OfficialRunSpeed * dt)
                            "the referee is at the ball when he releases it"

                    let ball = session.World.State.Ball.Position

                    if not touched then
                        if float ball.Z <= 0.0 || float ball.Vz > 0.0 then
                            touched <- true
                        else
                            Expect.isLessThanOrEqual (float ball.Z) lastHeight "the released ball falls to the ground"

                            lastHeight <- float ball.Z
                | _ -> ()

                previous <- dropping session |> Option.map _.Phase

            Expect.isTrue contact "the dropped ball was played"
            Expect.isSome authorizedAt "the drop was released"
            Expect.isGreaterThan heldTicks 0 "the ball was held before the release"
            Expect.isTrue touchedBeforeContact "the ball had touched the ground before anyone played it"

            let fall = sqrt (2.0 * height / float ctx.Config.Ball.Gravity)

            let contactTick =
                session.Events
                |> Seq.pick (fun ev ->
                    match ev.Data with
                    | EventData.RestartContact(_, _, SetPieceKind.DroppedBall) -> Some ev.Tick
                    | _ -> None)

            let elapsed =
                float (contactTick - authorizedAt.Value)
                / float SimulationClock.defaultClock.SubTicksPerSecond

            Expect.isGreaterThanOrEqual elapsed (fall - 0.05) "the receiver waited for the ball to fall"

    let tests =
        testList
            "FootballEngine.Core.Systems.Players.OfficialsTests"
            [ testCase
                  "the officials run at a bounded pace and never jump, through goals, restarts and open play"
                  (fun _ ->
                      let session = session 3UL 0.0
                      let cfg = session.Input.Context.Config.Referee
                      let dt = 1.0 / float SimulationClock.defaultClock.SubTicksPerSecond
                      // One tick of the top speed, and the float slack of the step that lands on a stand.
                      let maxStep = float cfg.OfficialRunSpeed * dt + 1e-9
                      let limit = 15 * 60 * 40 * 1<subtick>
                      let mutable restarts = 0
                      let mutable farthest = 0.0

                      while session.World.State.Tick < limit do
                          let before = officials session.World
                          step session

                          match session.World.State.Flow with
                          | MatchFlow.Restart _ -> restarts <- restarts + 1
                          | _ -> ()

                          for (name, a), (_, b) in List.zip before (officials session.World) do
                              let moved = sqrt (float ((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)))
                              farthest <- max farthest moved

                              if moved > maxStep then
                                  failtestf
                                      "the %s moved %.3f m in one tick at tick %d"
                                      name
                                      moved
                                      session.World.State.Tick

                              let speed = sqrt (float (b.Vx * b.Vx + b.Vy * b.Vy))
                              Expect.isLessThanOrEqual speed (float cfg.OfficialRunSpeed + 1e-9) $"the {name}'s speed"

                              Expect.isTrue
                                  (b.Gait >= 0.0f && b.Gait < 1.0f)
                                  $"the {name}'s stride clock stays in [0, 1)"

                          let near = session.World.Officials.NearAssistant
                          let far = session.World.Officials.FarAssistant
                          let line = Pitch.HalfWidth + cfg.AssistantOutside
                          Expect.equal near.Y (-line) "the near assistant stays on his line outside the touchline"
                          Expect.equal far.Y line "the far assistant stays on his line outside the touchline"
                          Expect.isGreaterThanOrEqual (float near.X) 0.0 "the near assistant stays in his half"
                          Expect.isLessThanOrEqual (float far.X) 0.0 "the far assistant stays in his half"

                      Expect.isGreaterThan restarts 0 "the run went through restarts, where the old stands jumped"
                      // A control on the measure itself: the officials did run, so a bound of zero would have failed.
                      Expect.isGreaterThan farthest (0.5 * maxStep) "the officials moved at speed during the run")

              testCase "no official stands on the ball at a restart, at both ends of the pitch" (fun _ ->
                  let session = session 3UL 0.0
                  let cfg = session.Input.Context.Config.Referee
                  // Time to walk from wherever play left him to a stand the clearance away, at the slowest gait. An
                  // official still standing where play left him at the award has not reached his stand yet.
                  let settle =
                      int (
                          float (cfg.AssistantRestartClearance + cfg.AssistantOutside)
                          / float cfg.OfficialFacePlaySpeed
                          * float SimulationClock.defaultClock.SubTicksPerSecond
                      )
                      * 1<subtick>

                  let mutable byLeftGoal = 0
                  let mutable byRightGoal = 0
                  let mutable onBall = []

                  while session.World.State.Flow <> MatchFlow.MatchEnded do
                      MatchSession.advanceTo (session.World.State.Tick + 40<subtick>) session
                      |> unwrap
                      |> ignore

                      match session.World.State.Flow with
                      | MatchFlow.Restart restart when
                          restart.Kind <> SetPieceKind.DroppedBall
                          && session.World.State.Tick - restart.AwardTick >= settle
                          ->
                          for name, official in officials session.World do
                              let speed = sqrt (float (official.Vx * official.Vx + official.Vy * official.Vy))

                              // Once he has stopped he is at his stand; on the way there he may pass the ball.
                              if speed < 0.1 then
                                  let gap =
                                      sqrt (
                                          float (
                                              (official.X - restart.Spot.X) * (official.X - restart.Spot.X)
                                              + (official.Y - restart.Spot.Y) * (official.Y - restart.Spot.Y)
                                          )
                                      )

                                  if
                                      name = "referee"
                                      && (restart.Kind = SetPieceKind.Corner || restart.Kind = SetPieceKind.GoalKick)
                                  then
                                      if restart.Spot.X < 0.0<meter> then
                                          byLeftGoal <- byLeftGoal + 1
                                      else
                                          byRightGoal <- byRightGoal + 1

                                  if gap < 3.0 then
                                      onBall <- (name, restart.Kind, restart.Spot.X, restart.Spot.Y, gap) :: onBall
                      | _ -> ()

                  Expect.isGreaterThan byLeftGoal 0 "restarts by one goal were seen"
                  Expect.isGreaterThan byRightGoal 0 "restarts by the other goal were seen"
                  Expect.isEmpty onBall $"no official stands on the ball: %A{onBall}")

              testCase
                  "the referee holds a dropped ball out at his stand, and it is played only after it lands"
                  (fun _ -> dropCase (fun seed -> session seed 1.0))

              testCase
                  "a referee too slow to be at the ball when the players are ready delays the drop until he is"
                  (fun _ ->
                      // At a walking pace he is still on his way when the players have settled, so only the wait for him
                      // keeps the release at his hands.
                      let slow seed =
                          sessionWith seed 1.0 (fun referee ->
                              { referee with
                                  OfficialRunSpeed = 1.0<meterPerSecond>
                                  OfficialAcceleration = 0.5<meterPerSecondSquared>
                                  OfficialFacePlaySpeed = 0.5<meterPerSecond> })

                      dropCase slow) ]
