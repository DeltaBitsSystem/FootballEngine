namespace FootballEngine.Lab

open System
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match
open ClipRenderer

/// Captures 10 fps tactical play clips with Decision X-Ray overlays and runs
/// fixed 6-second tactical micro-scenarios, rendering MP4s + PNG storyboards in pure F#.
module PlayFilm =

    let private intentLabel =
        function
        | IntentCode.BallCarry -> "D"
        | IntentCode.Support -> "S"
        | IntentCode.Press -> "P"
        | IntentCode.Mark -> "M"
        | IntentCode.Recover -> "R"
        | IntentCode.Cover -> "V"
        | IntentCode.HoldPosition -> "H"
        | IntentCode.ExecuteRun -> "X"
        | IntentCode.Regroup -> "G"
        | IntentCode.Contain -> "C"
        | IntentCode.Engage -> "E"
        | _ -> ""

    let private actionLabel (act: ContactAction voption) =
        match act with
        | ValueSome a ->
            match a.Kind with
            | ContactActionKind.ContactStandingTackle -> "TACKLE"
            | ContactActionKind.ContactSlidingTackle -> "SLIDE"
            | ContactActionKind.ContactShoulderChallenge -> "SHOULDER"
            | ContactActionKind.ContactShield -> "SHIELD"
            | ContactActionKind.ContactTrap -> "TRAP"
            | ContactActionKind.ContactStrike -> "STRIKE"
            | ContactActionKind.ContactHeader -> "HEAD"
            | ContactActionKind.ContactContain -> "CONTAIN"
        | ValueNone -> ""

    let private captureFrame (ctx: MatchContext) (world: World) (pendingEvents: ResizeArray<string>) : FrameSnap =
        let tick = int world.State.Tick

        let cSide, cSlot =
            match world.State.Ball.Control with
            | BallControl.Controlled(side, pid) ->
                (if side = ClubSide.Home then 0 else 1), MatchWorld.slotIndex ctx side pid
            | _ -> -1, -1

        let mutable chosenCode = 0
        let mutable chosenTarget = -1
        let mutable topOptions: DecisionOpt[] = [||]

        if cSide = 0 || cSide = 1 then
            let side = if cSide = 0 then ClubSide.Home else ClubSide.Away
            let team = MatchWorld.team world side

            match team.Proposals.TryGetValue cSlot with
            | true, prop ->
                match prop.Choice with
                | DeliverPass t ->
                    chosenCode <- 1
                    chosenTarget <- t
                | TakeShot -> chosenCode <- 2
                | ContestDuel -> chosenCode <- 3
                | ClearBall -> chosenCode <- 4
                | DeliverCross -> chosenCode <- 5
            | false, _ -> ()

            let res = world.Cognition.Plan.Result

            if
                res.Count > 0
                && world.Cognition.Plan.Side = side
                && world.Cognition.Plan.Slot = cSlot
            then
                topOptions <-
                    [| for i in 0 .. res.Count - 1 ->
                           { ActionCode = res.ActionCode[i]
                             TargetSlot = res.TargetSlot[i]
                             Value = res.Value[i] } |]
                    |> Array.sortByDescending _.Value
                    |> Array.truncate 4

        let players = ResizeArray<PlayerSnap>(22)

        for sideIdx, side in [ (0, ClubSide.Home); (1, ClubSide.Away) ] do
            let frame = (MatchWorld.team world side).Frame

            for slot in MatchWorld.activeSlots frame do
                players.Add
                    { Side = sideIdx
                      Slot = slot
                      X = Math.Round(float frame.PosX[slot], 2)
                      Y = Math.Round(float frame.PosY[slot], 2)
                      Vx = Math.Round(float frame.VelX[slot], 2)
                      Vy = Math.Round(float frame.VelY[slot], 2)
                      Facing = Math.Round(float frame.BodyFacing[slot], 3)
                      Intent = intentLabel frame.SteerIntent.Kind[slot]
                      Action = actionLabel frame.ContactActions[slot] }

        let secTotal = tick / 40

        { Tick = tick
          Minute = secTotal / 60
          Second = secTotal % 60
          HomeScore = world.State.HomeScore
          AwayScore = world.State.AwayScore
          BallX = Math.Round(float world.State.Ball.Position.X, 2)
          BallY = Math.Round(float world.State.Ball.Position.Y, 2)
          BallZ = Math.Round(float world.State.Ball.Position.Z, 2)
          BallVx = Math.Round(float world.State.Ball.Position.Vx, 2)
          BallVy = Math.Round(float world.State.Ball.Position.Vy, 2)
          CarrierSide = cSide
          CarrierSlot = cSlot
          ChosenCode = chosenCode
          ChosenTarget = chosenTarget
          TopOptions = topOptions
          Events = pendingEvents.ToArray()
          Players = players.ToArray() }

    let run (seed: uint64) (mirror: bool) (flatSkill: float32) (outDir: string) (cfg: BalanceConfig) : int =
        let baseCtx = SimulatorRunner.corpusContext cfg seed

        let ctx =
            if mirror then
                CollectiveAudit.mirrorContext flatSkill baseCtx
            else
                baseCtx

        let frames = ResizeArray<FrameSnap>(2400)
        let pendingEvents = ResizeArray<string>()
        let mutable goalFrame = -1
        let mutable turnoverFrame = -1
        let mutable counterFrame = -1
        let mutable buildupFrame = -1
        let mutable longestHoldStart = -1
        let mutable longestHoldTicks = 0
        let mutable currentCarrier = PlayerId -1
        let mutable currentHoldTicks = 0
        let mutable currentHoldStartFrame = 0
        let mutable passStreak = 0
        let mutable lastPossSide: ClubSide option = None
        let mutable possStartTick = 0<subtick>
        let mutable possCounterEligible = false

        let observe (world: World) (events: MatchEvent seq) =
            for ev in events do
                match ev.Data with
                | EventData.Goal(side, _, _, xg) ->
                    pendingEvents.Add(sprintf "GOAL %A (xG %.2f)" side xg)

                    if goalFrame < 0 && frames.Count > 20 then
                        goalFrame <- frames.Count
                | EventData.Shot(_, res, xg, _, _, _) -> pendingEvents.Add(sprintf "SHOT %A (xG %.2f)" res xg)
                | EventData.Pass(_, _, dist, _, ok, _, _, _, _) ->
                    if ok then
                        passStreak <- passStreak + 1

                        if passStreak >= 3 && buildupFrame < 0 && frames.Count > 20 then
                            buildupFrame <- frames.Count
                    else
                        passStreak <- 0

                    pendingEvents.Add(sprintf "PASS %.0fm %s" (float dist) (if ok then "ok" else "miss"))
                | EventData.Tackle _ ->
                    pendingEvents.Add("TACKLE")

                    if turnoverFrame < 0 && frames.Count > 25 then
                        turnoverFrame <- frames.Count
                | EventData.Dribble(_, ok, _, _) -> pendingEvents.Add(if ok then "DRIBBLE+" else "DRIBBLE-")
                | EventData.Foul _ -> pendingEvents.Add("FOUL")
                | EventData.Possession(side, _) ->
                    if lastPossSide <> Some side then
                        lastPossSide <- Some side
                        passStreak <- 0
                        possStartTick <- world.State.Tick
                        let dir = MatchMath.goalDirection side
                        possCounterEligible <- float world.State.Ball.Position.X * dir < -5.0
                | _ -> ()

            if world.State.Flow = MatchFlow.Live then
                match world.State.Ball.Control with
                | BallControl.Controlled(side, pid) ->
                    if pid = currentCarrier then
                        currentHoldTicks <- currentHoldTicks + 1
                    else
                        currentCarrier <- pid
                        currentHoldTicks <- 1
                        currentHoldStartFrame <- frames.Count

                    if currentHoldTicks > longestHoldTicks && frames.Count > 15 then
                        longestHoldTicks <- currentHoldTicks
                        longestHoldStart <- currentHoldStartFrame

                    let dir = MatchMath.goalDirection side

                    if
                        possCounterEligible
                        && counterFrame < 0
                        && world.State.Tick - possStartTick <= 240<subtick>
                        && float world.State.Ball.Position.X * dir >= 10.0
                        && frames.Count > 20
                    then
                        counterFrame <- frames.Count
                | _ ->
                    currentCarrier <- PlayerId -1
                    currentHoldTicks <- 0

            let tick = int world.State.Tick

            if tick % 4 = 0 && world.State.Flow = MatchFlow.Live then
                frames.Add(captureFrame ctx world pendingEvents)
                pendingEvents.Clear()

        SimulatorRunner.runContextObserved ctx seed observe |> ignore

        let totalFrames = frames.Count

        let makeWindow (name: string) (title: string) (center: int) : ClipSpec option =
            if center < 0 || totalFrames < 10 then
                None
            else
                let startF = max 0 (min (totalFrames - 60) (center - 30))
                let endF = min totalFrames (startF + 60)

                Some
                    { Name = name
                      Title = title
                      StartFrame = startF
                      EndFrame = endF }

        let clips =
            [ makeWindow "goal" "Goal Sequence" (if goalFrame >= 0 then goalFrame - 15 else -1)
              makeWindow
                  "longest_hold"
                  (sprintf "Longest Hold (%.1fs)" (float longestHoldTicks / 40.0))
                  (longestHoldStart + 25)
              makeWindow "counter" "Counter Transition" counterFrame
              makeWindow "turnover" "Challenge & Turnover" turnoverFrame
              makeWindow "buildup" "Multi-Pass Buildup" buildupFrame ]
            |> List.choose id

        let clips =
            if clips.IsEmpty && totalFrames >= 20 then
                [ { Name = "sample"
                    Title = "Open Play Sample"
                    StartFrame = 0
                    EndFrame = min totalFrames 60 } ]
            else
                clips

        ClipRenderer.renderClips outDir clips (frames.ToArray())
        0

    let private setPos (frame: TeamFrame) (slot: int) (x: float32) (y: float32) =
        frame.PosX[slot] <- x
        frame.PosY[slot] <- y
        frame.VelX[slot] <- 0.0f
        frame.VelY[slot] <- 0.0f

    let private runScenario
        (name: string)
        (title: string)
        (homePhil: Philosophy)
        (awayPhil: Philosophy)
        (setup: MatchContext -> World -> unit)
        (cfg: BalanceConfig)
        (outDir: string)
        =
        let baseCtx =
            CollectiveAudit.mirrorContext 70.0f (SimulatorRunner.corpusContext cfg 42UL)

        let tacticsOf p =
            TacticsConfig.ofInstructions (string (Philosophy.formation p)) (Philosophy.instructions p)

        let ctx =
            { baseCtx with
                HomeClub =
                    { baseCtx.HomeClub with
                        BaseTactics = tacticsOf homePhil }
                AwayClub =
                    { baseCtx.AwayClub with
                        BaseTactics = tacticsOf awayPhil } }

        match Simulator.start Scheduler.systems ctx 42UL MatchRunMode.Fast with
        | Error err -> failwithf "scenario %s failed: %A" name err
        | Ok session ->
            // Advance 1 tick past kickoff so match flow is Live, then stage positions & ball.
            MatchSession.advanceTo 4<subtick> session |> ignore
            session.World.State.Flow <- MatchFlow.Live
            setup ctx session.World

            let frames = ResizeArray<FrameSnap>(64)
            let pendingEvents = ResizeArray<string>()

            for step in 1..240 do
                let targetTick = session.World.State.Tick + 1<subtick>

                match MatchSession.advanceTo targetTick session with
                | Ok adv ->
                    for ev in adv.Events do
                        match ev.Data with
                        | EventData.Pass(_, _, d, _, ok, _, _, _, _) ->
                            pendingEvents.Add(sprintf "PASS %.0fm %s" (float d) (if ok then "ok" else "miss"))
                        | EventData.Shot(_, res, xg, _, _, _) -> pendingEvents.Add(sprintf "SHOT %A (%.2f)" res xg)
                        | EventData.Goal(s, _, _, _) -> pendingEvents.Add(sprintf "GOAL %A" s)
                        | EventData.Tackle _ -> pendingEvents.Add("TACKLE")
                        | EventData.Foul _ -> pendingEvents.Add("FOUL")
                        | _ -> ()

                    if step % 4 = 0 then
                        frames.Add(captureFrame ctx session.World pendingEvents)
                        pendingEvents.Clear()
                | Error _ -> ()

            let clips =
                [ { Name = name
                    Title = title
                    StartFrame = 0
                    EndFrame = frames.Count } ]

            ClipRenderer.renderClips outDir clips (frames.ToArray())

    /// Runs 4 fixed 6-second tactical micro-scenarios for deterministic Before/After comparison.
    let runScenarios (outDir: string) (cfg: BalanceConfig) : int =
        let giveBallTo (ctx: MatchContext) (world: World) (side: ClubSide) (slot: int) =
            let frame = (MatchWorld.team world side).Frame

            let pid =
                if side = ClubSide.Home then
                    ctx.HomeLineup.Profiles[slot].Id
                else
                    ctx.AwayLineup.Profiles[slot].Id

            world.State.Ball.Control <- BallControl.Controlled(side, pid)

            world.State.Ball.Position <-
                { world.State.Ball.Position with
                    X =
                        float frame.PosX[slot] * 1.0<meter>
                        + float (MatchMath.goalDirection side) * 0.35<meter>
                    Y = float frame.PosY[slot] * 1.0<meter>
                    Z = 0.11<meter>
                    Vx = 0.0<meterPerSecond>
                    Vy = 0.0<meterPerSecond>
                    Vz = 0.0<meterPerSecond> }

        // 1. Buildup under high press
        runScenario
            "buildup_press"
            "Scenario 1: Buildup vs High Press"
            Philosophy.Possession
            Philosophy.Pressing
            (fun ctx w ->
                setPos w.Home.Frame 2 -34.0f -8.0f
                setPos w.Home.Frame 5 -20.0f 0.0f
                setPos w.Home.Frame 1 -32.0f 12.0f
                setPos w.Home.Frame 3 -26.0f -20.0f
                setPos w.Away.Frame 9 -28.0f -6.0f
                setPos w.Away.Frame 10 -22.0f 6.0f
                giveBallTo ctx w ClubSide.Home 2)
            cfg
            outDir

        // 2. 3v2 Counter-attack transition
        runScenario
            "counter_3v2"
            "Scenario 2: Counter 3v2"
            Philosophy.Counter
            Philosophy.Possession
            (fun ctx w ->
                setPos w.Home.Frame 6 -8.0f 0.0f
                setPos w.Home.Frame 9 10.0f -10.0f
                setPos w.Home.Frame 10 12.0f 12.0f
                setPos w.Home.Frame 7 2.0f 20.0f
                setPos w.Away.Frame 2 18.0f -4.0f
                setPos w.Away.Frame 3 20.0f 8.0f
                setPos w.Away.Frame 5 -2.0f -6.0f
                giveBallTo ctx w ClubSide.Home 6)
            cfg
            outDir

        // 3. Low block breakdown at edge of box
        runScenario
            "low_block_box"
            "Scenario 3: Low Block Breakdown"
            Philosophy.Fluid
            Philosophy.Fortress
            (fun ctx w ->
                setPos w.Home.Frame 8 26.0f 0.0f
                setPos w.Home.Frame 9 36.0f -6.0f
                setPos w.Home.Frame 10 34.0f 12.0f
                setPos w.Home.Frame 7 24.0f -18.0f
                setPos w.Away.Frame 2 38.0f -5.0f
                setPos w.Away.Frame 3 38.0f 5.0f
                setPos w.Away.Frame 5 30.0f -2.0f
                setPos w.Away.Frame 6 30.0f 8.0f
                giveBallTo ctx w ClubSide.Home 8)
            cfg
            outDir

        // 4. Defensive transition / Rest Defense after turnover
        runScenario
            "turnover_restdef"
            "Scenario 4: Turnover & Rest Defense"
            Philosophy.Counter
            Philosophy.Pressing
            (fun ctx w ->
                setPos w.Away.Frame 9 20.0f 0.0f
                setPos w.Away.Frame 10 12.0f -14.0f
                setPos w.Away.Frame 7 10.0f 14.0f
                setPos w.Home.Frame 2 4.0f -4.0f
                setPos w.Home.Frame 3 6.0f 6.0f
                setPos w.Home.Frame 5 18.0f 4.0f
                giveBallTo ctx w ClubSide.Away 9)
            cfg
            outDir

        0
