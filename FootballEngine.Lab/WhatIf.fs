namespace FootballEngine.Lab

open System
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Asks the engine what a choice was worth instead of asking the choices that were made. A belief fitted to the shots
/// players took only knows the situations they liked; here the same moment is played on many times, shooting at once
/// in some and going on as the player would in the rest.
module WhatIf =

    /// One attacking moment and what came of it over all its replays, in goals per replay.
    type Moment =
        {
            Distance: float
            Angle: float
            Finishing: float
            Near: int
            Blocked: int
            /// The angle between where the body faces and the goal, in radians.
            Turn: float
            Believed: float
            /// Goals scored from the shot itself, before anything else could follow.
            ShotScored: float
            /// Goals for less goals against over the horizon, after shooting and after the best other choice.
            ShotNet: float
            OtherNet: float
            /// The best other choice (Decision's option codes), what it is worth on its own and what the planner makes
            /// of it once it has looked at what could follow.
            OtherCode: int
            OtherAlone: float
            OtherPlanned: float
            Replays: int
        }

    let private perSecond = 40
    /// Long enough for the attack to end one way or another, short enough to still belong to this choice.
    let private horizon = 12 * perSecond
    /// A struck ball is in, saved or gone by then.
    let private shotWindow = 3 * perSecond

    let private outcome (side: ClubSide) (fork: MatchSession) : struct (float * float) =
        let state = fork.World.State
        let start = int state.Tick
        let home0, away0 = state.HomeScore, state.AwayScore
        let mutable direct = 0.0
        let mutable net = 0.0
        let mutable running = true

        while running do
            match MatchSession.advanceSilentlyTo (fork.World.State.Tick + 1<subtick>) fork with
            | Error _ -> running <- false
            | Ok _ ->
                let elapsed = int fork.World.State.Tick - start
                let h = float (fork.World.State.HomeScore - home0)
                let a = float (fork.World.State.AwayScore - away0)
                let scored = if side = ClubSide.Home then h - a else a - h

                if scored <> 0.0 then
                    net <- scored

                    if scored > 0.0 && elapsed <= shotWindow then
                        direct <- 1.0

                if
                    scored <> 0.0
                    || elapsed >= horizon
                    || fork.World.State.Flow = MatchFlow.MatchEnded
                then
                    running <- false

        struct (direct, net)

    /// Plays the match on from a moment with one choice already made.
    let private after (session: MatchSession) side slot (choice: PlayerActionChoice) (luck: Rng) =
        let fork = MatchFork.copy session
        fork.Rng <- luck
        fork.World.Cognition.Plan.Active <- false
        let tick = fork.World.State.Tick

        (MatchWorld.team fork.World side).Proposals[ slot ] <-
            { Choice = choice
              DecidedAt = tick
              ExpiresAt = tick + session.Input.Context.Config.Movement.CommittedRunDuration }

        outcome side fork

    /// What the carrier would do here if he could not shoot: the planner's own best among the other options.
    let private bestOther (ctx: MatchContext) (session: MatchSession) side slot =
        let mind = MatchFork.copy session

        PlayerDecision.choose ctx mind.World side slot mind.World.State.Tick (Rng.ofSeed 1UL)
        |> ignore

        let plan = mind.World.Cognition.Plan
        let mutable best = -1

        for i in 0 .. plan.Result.Count - 1 do
            if
                plan.Result.ActionCode[i] <> 2
                && (best < 0 || plan.Result.Value[i] > plan.Result.Value[best])
            then
                best <- i

        if best < 0 then
            None
        else
            let choice =
                match plan.Result.ActionCode[best] with
                | 1 -> DeliverPass plan.Result.TargetSlot[best]
                | 3 -> ContestDuel
                | 4 -> ClearBall
                | _ -> DeliverCross

            Some(choice, plan.Result.ActionCode[best], plan.Options.Utility[best], plan.Result.Value[best])

    let private reach = 32.0
    /// A shot belief also has to know that nothing comes of a shot from the halfway line.
    let private farReach = 60.0

    /// Attacking moments of one match. With `compare` each is also played on with the best other choice; without it only
    /// the shot is tried, which is all a shot belief needs.
    let private momentsOf (cfg: BalanceConfig) (compare: bool) (seed: uint64) (replays: int) : Moment[] =
        let session = SimulatorRunner.openSession cfg seed
        let ctx = session.Input.Context
        let found = ResizeArray<Moment>()
        let mutable next = 0

        while session.World.State.Flow <> MatchFlow.MatchEnded do
            match MatchSession.advanceSilentlyTo (session.World.State.Tick + 1<subtick>) session with
            | Error error -> failwithf "match did not advance: %A" error
            | Ok _ -> ()

            let world = session.World
            let tick = int world.State.Tick

            if
                tick >= next
                && world.State.Flow = MatchFlow.Live
                && world.State.Ball.PendingStrike.IsNone
            then
                match MatchWorld.ballCarrier ctx world with
                | ValueSome(struct (side, slot, _)) when slot <> 0 && not world.Cognition.Plan.Active ->
                    let struct (distance, angle, finishing, near, blocked, turn) =
                        PlayerDecision.shotInputs ctx world side slot

                    let other =
                        if distance >= (if compare then reach else farReach) then
                            None
                        elif compare then
                            bestOther ctx session side slot
                        else
                            Some(TakeShot, 2, 0.0, 0.0)

                    match other with
                    | Some(choice, code, alone, planned) ->
                        // Close to goal moments are few and matter most, so they are looked at more often.
                        next <-
                            tick
                            + (if distance < 16.5 then 10
                               elif distance < reach then 60
                               else 120)

                        let believed = PlayerDecision.xGValue ctx world side slot
                        let mutable direct = 0.0
                        let mutable shotNet = 0.0
                        let mutable otherNet = 0.0

                        for k in 1..replays do
                            let luck = Rng.ofSeed (seed ^^^ (uint64 tick * 0x9E3779B97F4A7C15UL) ^^^ uint64 k)
                            let struct (d, n) = after session side slot TakeShot luck
                            direct <- direct + d
                            shotNet <- shotNet + n

                            if compare then
                                let struct (_, n) = after session side slot choice luck
                                otherNet <- otherNet + n

                        let r = float replays

                        found.Add
                            { Distance = distance
                              Angle = angle
                              Finishing = finishing
                              Near = near
                              Blocked = blocked
                              Turn = turn
                              Believed = believed
                              ShotScored = direct / r
                              ShotNet = shotNet / r
                              OtherNet = otherNet / r
                              OtherCode = code
                              OtherAlone = alone
                              OtherPlanned = planned
                              Replays = replays }
                    | None -> ()
                | _ -> ()

        found.ToArray()

    let private seeds (seedBase: uint64) (matches: int) =
        [| for i in 0 .. matches - 1 -> seedBase + uint64 i * 1013UL |]

    let collect (cfg: BalanceConfig) (seedBase: uint64) (matches: int) (replays: int) : Moment[] =
        seeds seedBase matches
        |> Array.Parallel.collect (fun seed -> momentsOf cfg true seed replays)

    /// The same moments with only the shot tried: what a shot belief is fitted to.
    let shots (cfg: BalanceConfig) (seedBase: uint64) (matches: int) (replays: int) : Moment[] =
        seeds seedBase matches
        |> Array.Parallel.collect (fun seed -> momentsOf cfg false seed replays)

    let private table (title: string) (moments: Moment[]) (keys: (string * (Moment -> bool)) list) =
        printfn "  %s" title

        printfn
            "    %-16s %7s %9s %9s %9s %9s %9s %7s"
            ""
            "moments"
            "believed"
            "scored"
            "shot net"
            "other"
            "shoot +"
            "s.e."

        for label, keep in keys do
            let band = moments |> Array.filter keep

            if band.Length > 1 then
                let mean f = band |> Array.averageBy f
                let gain = mean (fun m -> m.ShotNet - m.OtherNet)

                let error =
                    sqrt (
                        (band |> Array.sumBy (fun m -> (m.ShotNet - m.OtherNet - gain) ** 2.0))
                        / float (band.Length - 1)
                        / float band.Length
                    )

                printfn
                    "    %-16s %7d %9.4f %9.4f %9.4f %9.4f %+9.4f %7.4f"
                    label
                    band.Length
                    (mean _.Believed)
                    (mean _.ShotScored)
                    (mean _.ShotNet)
                    (mean _.OtherNet)
                    gain
                    error

    let private between low high f =
        fun (m: Moment) -> f m >= low && f m < high

    /// How much of what the planner adds to a choice by looking ahead comes true: realised value regressed on the
    /// choice's own value and on what the search added to it. A search that keeps the best of many guesses keeps the
    /// luckiest ones too, so the second slope is below one.
    let foresight (moments: Moment[]) : struct (float * float * float) =
        let x1 = moments |> Array.map _.OtherAlone
        let x2 = moments |> Array.map (fun m -> m.OtherPlanned - m.OtherAlone)
        let y = moments |> Array.map _.OtherNet
        let m1, m2, my = Array.average x1, Array.average x2, Array.average y

        let cross (a: float[]) ma (b: float[]) mb =
            Array.fold2 (fun t p q -> t + (p - ma) * (q - mb)) 0.0 a b

        let s11, s22, s12 = cross x1 m1 x1 m1, cross x2 m2 x2 m2, cross x1 m1 x2 m2
        let s1y, s2y = cross x1 m1 y my, cross x2 m2 y my
        let det = s11 * s22 - s12 * s12
        let b1 = (s22 * s1y - s12 * s2y) / det
        let b2 = (s11 * s2y - s12 * s1y) / det
        struct (my - b1 * m1 - b2 * m2, b1, b2)

    let run (cfg: BalanceConfig) (seedBase: uint64) (matches: int) (replays: int) =
        let moments = collect cfg seedBase matches replays

        printfn
            "%d attacking moments of %d matches, each played on %d times shooting at once and %d with the best other choice"
            moments.Length
            matches
            replays
            replays

        let bands edges f =
            edges
            |> List.pairwise
            |> List.map (fun (low, high) -> $"{low}-{high}", between low high f)

        table "by distance (m)" moments (bands [ 0.0; 6.0; 9.0; 11.0; 14.0; 16.5; 20.0; 25.0; 32.0 ] _.Distance)

        let facing = moments |> Array.filter (fun m -> m.Turn < 1.0)

        table "facing goal, by distance" facing (bands [ 0.0; 6.0; 9.0; 11.0; 14.0; 16.5; 20.0; 25.0; 32.0 ] _.Distance)
        table "by turn from goal (rad)" moments (bands [ 0.0; 0.5; 1.0; 1.5; 2.0; 3.2 ] _.Turn)
        table "by goal angle (rad)" moments (bands [ 0.0; 0.1; 0.2; 0.3; 0.4; 0.6; 0.8; 3.2 ] _.Angle)

        let near = moments |> Array.filter (fun m -> m.Distance < 20.0)

        table "within 20 m, by bodies in the lane" near [ for b in 0..4 -> $"{b}", (fun (m: Moment) -> m.Blocked = b) ]

        table "within 20 m, by opponents pressing" near [ for b in 0..5 -> $"{b}", (fun (m: Moment) -> m.Near = b) ]

        printfn "  the best other choice: its own value, what the planner makes of it, what came of it"
        printfn "    %-16s %7s %9s %9s %9s %9s" "" "moments" "alone" "planned" "realised" "s.e."

        for code, name in [ 1, "pass"; 3, "carry"; 4, "clear"; 5, "cross" ] do
            for low, high in [ 0.0, 16.5; 16.5, 32.0 ] do
                let band =
                    moments
                    |> Array.filter (fun m -> m.OtherCode = code && m.Distance >= low && m.Distance < high)

                if band.Length > 1 then
                    let net = band |> Array.averageBy _.OtherNet

                    printfn
                        "    %-16s %7d %9.4f %9.4f %9.4f %9.4f"
                        $"{name} {low}-{high}"
                        band.Length
                        (band |> Array.averageBy _.OtherAlone)
                        (band |> Array.averageBy _.OtherPlanned)
                        net
                        (sqrt (
                            (band |> Array.sumBy (fun m -> (m.OtherNet - net) ** 2.0))
                            / float (band.Length - 1)
                            / float band.Length
                        ))

        let struct (constant, own, added) = foresight moments
        printfn "  realised = %.4f + %.2f x own value + %.2f x what looking ahead added" constant own added

    /// One moment of a carrier with a pass on and what came of the best pass and of the best thing to do without passing.
    type private PassMoment =
        { From: float
          Options: int
          PassAlone: float
          PassNet: float
          KeepAlone: float
          KeepNet: float }

    /// Whether men pass too little: at each moment of the attacking half the best pass is played on, and so is the best
    /// other choice. Also says how often there is a pass on at all, and what rules the team-mates out when there is not.
    let passes (cfg: BalanceConfig) (seedBase: uint64) (matches: int) (replays: int) =
        let struct (moments, denied) =
            seeds seedBase matches
            |> Array.Parallel.map (fun seed ->
                let session = SimulatorRunner.openSession cfg seed
                let ctx = session.Input.Context
                let found = ResizeArray<PassMoment>()
                // Team-mates looked at, unseen, facing away, offside, lane cut and in the air, race lost.
                let denied = Array.zeroCreate<int> 6
                let mutable next = 0

                while session.World.State.Flow <> MatchFlow.MatchEnded do
                    match MatchSession.advanceSilentlyTo (session.World.State.Tick + 1<subtick>) session with
                    | Error error -> failwithf "match did not advance: %A" error
                    | Ok _ -> ()

                    let world = session.World
                    let tick = int world.State.Tick

                    if
                        tick >= next
                        && world.State.Flow = MatchFlow.Live
                        && world.State.Ball.PendingStrike.IsNone
                    then
                        match MatchWorld.ballCarrier ctx world with
                        | ValueSome(struct (side, slot, _)) when slot <> 0 && not world.Cognition.Plan.Active ->
                            let frame = (MatchWorld.team world side).Frame

                            let from =
                                float (
                                    MatchMath.distanceToGoal
                                        side
                                        (MatchWorld.posX frame slot)
                                        (MatchWorld.posY frame slot)
                                )

                            if from < 45.0 then
                                next <- tick + 60
                                let mind = MatchFork.copy session

                                PlayerDecision.choose ctx mind.World side slot mind.World.State.Tick (Rng.ofSeed 1UL)
                                |> ignore

                                let plan = mind.World.Cognition.Plan
                                let mutable pass, keep, options = -1, -1, 0

                                for i in 0 .. plan.Result.Count - 1 do
                                    if plan.Result.ActionCode[i] = 1 then
                                        options <- options + 1

                                        if pass < 0 || plan.Options.Utility[i] > plan.Options.Utility[pass] then
                                            pass <- i
                                    elif keep < 0 || plan.Options.Utility[i] > plan.Options.Utility[keep] then
                                        keep <- i

                                let line =
                                    MatchWorld.offsideLine world side
                                    + cfg.ExpectedValue.OffsideReadMargin * MatchMath.goalDirection side

                                for mate in MatchWorld.activeSlots frame do
                                    if mate <> slot && mate <> 0 then
                                        denied[0] <- denied[0] + 1

                                        if (frame.PerceivedTeammates[slot] >>> mate) &&& 1UL <> 1UL then
                                            denied[1] <- denied[1] + 1
                                        elif not frame.FaceCone[mate] then
                                            denied[2] <- denied[2] + 1
                                        elif
                                            PlayerDecision.offsideRiskFromLine line side (MatchWorld.posX frame mate)
                                        then
                                            denied[3] <- denied[3] + 1
                                        elif not frame.LaneClear[mate] then
                                            denied[4] <- denied[4] + 1

                                if pass >= 0 && keep >= 0 then
                                    let keeping =
                                        match plan.Result.ActionCode[keep] with
                                        | 2 -> TakeShot
                                        | 3 -> ContestDuel
                                        | 4 -> ClearBall
                                        | _ -> DeliverCross

                                    let mutable passNet = 0.0
                                    let mutable keepNet = 0.0

                                    for k in 1..replays do
                                        let luck =
                                            Rng.ofSeed (seed ^^^ (uint64 tick * 0x9E3779B97F4A7C15UL) ^^^ uint64 k)

                                        let struct (_, n) =
                                            after session side slot (DeliverPass plan.Result.TargetSlot[pass]) luck

                                        let struct (_, m) = after session side slot keeping luck
                                        passNet <- passNet + n
                                        keepNet <- keepNet + m

                                    found.Add
                                        { From = from
                                          Options = options
                                          PassAlone = plan.Options.Utility[pass]
                                          PassNet = passNet / float replays
                                          KeepAlone = plan.Options.Utility[keep]
                                          KeepNet = keepNet / float replays }
                                else
                                    found.Add
                                        { From = from
                                          Options = 0
                                          PassAlone = 0.0
                                          PassNet = 0.0
                                          KeepAlone = 0.0
                                          KeepNet = 0.0 }
                        | _ -> ()

                struct (found.ToArray(), denied))
            |> fun all ->
                struct (all |> Array.collect (fun (struct (m, _)) -> m),
                        Array.init 6 (fun i -> all |> Array.sumBy (fun (struct (_, d)) -> d[i])))

        printfn "%d moments of %d matches" moments.Length matches

        printfn
            "  %-10s %7s %7s %7s | %8s %8s %8s | %8s %8s %8s | %8s"
            "distance"
            "moments"
            "pass on"
            "choices"
            "pass"
            "came of"
            "s.e."
            "keep"
            "came of"
            "s.e."
            "pass +"

        for low, high in [ 0.0, 16.5; 16.5, 25.0; 25.0, 35.0; 35.0, 45.0 ] do
            let band = moments |> Array.filter (fun m -> m.From >= low && m.From < high)
            let on = band |> Array.filter (fun m -> m.Options > 0)

            if on.Length > 1 then
                let error f =
                    let mean = on |> Array.averageBy f

                    sqrt (
                        (on |> Array.sumBy (fun m -> (f m - mean) ** 2.0))
                        / float (on.Length - 1)
                        / float on.Length
                    )

                printfn
                    "  %-10s %7d %6.1f%% %7.2f | %8.4f %8.4f %8.4f | %8.4f %8.4f %8.4f | %+8.4f"
                    $"{low}-{high}"
                    band.Length
                    (100.0 * float on.Length / float band.Length)
                    (on |> Array.averageBy (fun m -> float m.Options))
                    (on |> Array.averageBy _.PassAlone)
                    (on |> Array.averageBy _.PassNet)
                    (error _.PassNet)
                    (on |> Array.averageBy _.KeepAlone)
                    (on |> Array.averageBy _.KeepNet)
                    (error _.KeepNet)
                    (on |> Array.averageBy (fun m -> m.PassNet - m.KeepNet))

        let share i =
            100.0 * float denied[i] / float (max 1 denied[0])

        printfn
            "  team-mates ruled out: unseen %.0f %%, facing away %.0f %%, offside %.0f %%, lane cut (only through the air) %.0f %%"
            (share 1)
            (share 2)
            (share 3)
            (share 4)
