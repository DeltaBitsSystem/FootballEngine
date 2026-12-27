namespace FootballEngine.Lab

open FootballEngine

open System
open FootballEngine.Core.Match

/// Keeper diagnosis over corpus matches. Every shot on target is followed tick by tick through the keeper's own
/// decision (KeeperSave.assess) and sorted into one outcome bucket, so a keeper change can be checked against the
/// cause it targets rather than against the goal count alone.
module KeeperReport =

    /// What decided a shot on target. Assigned in priority order: a goal after hand contact is a parry into the
    /// goal, a save is a save whether or not he dived, and a dive without hand contact is judged by the keeper's
    /// last decision before the ball crossed his plane.
    type private Bucket =
        | Outside
        | Reacting
        | Unreachable
        | DivedNoHand
        | ParryGoal
        | Stopped
        | Other

    /// A strike at goal from an attacker, tracked from the strike until its shot resolves.
    type private Flight =
        {
            Key: int64
            Shooter: PlayerId
            Attacker: ClubSide
            Keeper: PlayerId
            KeeperSlot: int
            GoalX: float
            StrikeX: float
            StrikeY: float
            Speed: float
            KeeperDistance: float
            StrikeTick: int64
            Context: string
            mutable PrevX: float
            mutable PrevY: float
            mutable PrevZ: float
            /// The keeper's decision on the last sample before the ball crossed his plane.
            mutable Decision: KeeperSave.Assessment
            /// The first decision he took once his reaction had run out, with its distances, and when it came.
            mutable ReactedAt: float
            mutable FirstRequired: float
            mutable FirstReach: float
            mutable Crossed: bool
            mutable CrossSeconds: float
            mutable CrossY: float
            mutable CrossZ: float
            mutable KeeperY: float
            mutable Dived: bool
            mutable HandContact: bool
            mutable Scored: bool
            mutable Saved: bool
            mutable ShotOnTarget: bool
            mutable Resolved: bool
            /// The tick the ball stopped carrying this strike. Its resolution events are applied one step later.
            mutable LostAt: int64 option
        }

    /// A shot on target once its flight is over.
    type private Trace =
        { Bucket: Bucket
          Scored: bool
          Stopped: bool
          Distance: float
          CrossAbsY: float
          Straight: bool
          KeeperDistance: float
          Speed: float
          Required: float
          Reach: float
          Context: string
          FirstRequired: float
          FirstReach: float
          ReactedAt: float
          CrossSeconds: float
          GeoRequired: float }

    /// Shoulder height of an average keeper: the height a save's distance is measured from in the diagnosis.
    let private shoulderHeight = 1.88 * 0.82

    let private isStrike (ball: BallState) (key: int64) =
        match ball.Trajectory, ball.Impulse with
        | Some(TrajectoryIntent.Struck _), Some impulse -> int64 (SimTick.value impulse.ContactTick) = key
        | _ -> false

    /// Follows one match through its observer callback. Each flight is sampled on every subtick, so the keeper's
    /// decision is the one he held when the ball reached his plane, not one reconstructed afterwards.
    type private Tracer(cfg: BalanceConfig, seed: uint64) =
        let ctx = SimulatorRunner.corpusContext cfg seed

        let system: SystemContext =
            { Ctx = ctx
              Clock = SimulationClock.defaultClock }

        let perSecond = float system.Clock.SubTicksPerSecond
        let traces = ResizeArray<Trace>()
        let mutable current: Flight option = None
        let mutable goals = 0
        let mutable saves = 0
        let mutable untracked = 0
        let mutable lastSave = -1000000000L

        let finish (f: Flight) =
            let inFrame =
                f.Crossed
                && abs f.CrossY <= float Pitch.GoalHalfWidth
                && f.CrossZ >= 0.0
                && f.CrossZ <= float Pitch.GoalHeight

            if inFrame || f.ShotOnTarget || f.Scored || f.Saved then
                let y = if f.Crossed then f.CrossY else f.PrevY
                let dx = f.StrikeX - f.GoalX

                let bucket =
                    if f.Scored && f.HandContact then
                        ParryGoal
                    elif f.Saved then
                        Stopped
                    elif f.Dived then
                        DivedNoHand
                    else
                        match f.Decision with
                        | KeeperSave.OutsideHisArea -> Outside
                        | KeeperSave.StillReacting _ -> Reacting
                        | KeeperSave.WaitingForTheBall _ -> Reacting
                        | KeeperSave.OutOfReach _ -> Unreachable
                        | _ -> Other

                let required, reach =
                    match f.Decision with
                    | KeeperSave.OutOfReach(required, reach, _) -> required, reach
                    | _ -> nan, nan

                let geoRequired =
                    if f.Crossed then
                        let lateral = f.CrossY - f.KeeperY
                        let vertical = f.CrossZ - shoulderHeight
                        sqrt (lateral * lateral + vertical * vertical)
                    else
                        nan

                traces.Add
                    { Bucket = bucket
                      Scored = f.Scored
                      Stopped = f.Saved
                      Distance = sqrt (dx * dx + f.StrikeY * f.StrikeY)
                      CrossAbsY = abs y
                      Straight = abs (y - f.KeeperY) < 1.0
                      KeeperDistance = f.KeeperDistance
                      Speed = f.Speed
                      Required = required
                      Reach = reach
                      Context = f.Context
                      FirstRequired = f.FirstRequired
                      FirstReach = f.FirstReach
                      ReactedAt = f.ReactedAt
                      CrossSeconds = (if f.Crossed then f.CrossSeconds else nan)
                      GeoRequired = geoRequired }

        member _.Traces = traces
        member _.Goals = goals
        member _.Saves = saves
        member _.Untracked = untracked

        member _.Observe(world: World, events: MatchEvent seq) =
            let ball = world.State.Ball
            let tracked = current |> Option.map _.Shooter

            for ev in events do
                match ev.Data with
                | EventData.Goal _ -> goals <- goals + 1
                | EventData.Save _ ->
                    saves <- saves + 1
                    lastSave <- int64 world.State.Tick
                | EventData.Shot(shooter, r, _, _, _, _) ->
                    match r with
                    | ShotResult.OnTarget _ when Some shooter <> tracked -> untracked <- untracked + 1
                    | _ -> ()
                | _ -> ()


            match current with
            | Some f ->
                for ev in events do
                    match ev.Data with
                    | EventData.Shot(shooter, result, _, _, _, _) when shooter = f.Shooter ->
                        f.Resolved <- true

                        f.ShotOnTarget <-
                            (match result with
                             | ShotResult.OnTarget _ -> true
                             | _ -> false)
                    | EventData.Save(_, shooter) when shooter = f.Shooter -> f.Saved <- true
                    | EventData.Goal(side, _, _, _) when side = f.Attacker -> f.Scored <- true
                    | EventData.KeeperDive(keeper, _, _, _, _) when keeper = f.Keeper -> f.Dived <- true
                    | EventData.PhysicalContact record when
                        record.Actor = f.Keeper
                        && record.SurfaceA = ContactSurface.ContactHand
                        && record.BallTouched
                        ->
                        f.HandContact <- true
                    | _ -> ()

                let now = int64 world.State.Tick

                if not f.Resolved && isStrike ball f.Key then
                    let defender = MatchWorld.oppOf f.Attacker
                    let team = MatchWorld.team world defender
                    let keeperX = float (MatchWorld.posX team.Frame f.KeeperSlot)
                    let keeperY = float (MatchWorld.posY team.Frame f.KeeperSlot)
                    let radius = float ball.Radius
                    let x = float ball.Position.X
                    let y = float ball.Position.Y
                    let z = float ball.Position.Z + radius
                    let elapsed = float (now - f.StrikeTick) / perSecond

                    if not f.Crossed then
                        let before = f.PrevX - keeperX
                        let after = x - keeperX

                        if before * after <= 0.0 && before <> after then
                            let t = before / (before - after)
                            f.Crossed <- true
                            f.CrossSeconds <- elapsed
                            f.CrossY <- f.PrevY + (y - f.PrevY) * t
                            f.CrossZ <- f.PrevZ + (z - f.PrevZ) * t
                            f.KeeperY <- keeperY
                        else
                            let decision = KeeperSave.assess system world defender
                            f.Decision <- decision
                            f.KeeperY <- keeperY

                            match decision with
                            | KeeperSave.OutOfReach(required, reach, _) when Double.IsNaN f.ReactedAt ->
                                f.ReactedAt <- elapsed
                                f.FirstRequired <- required
                                f.FirstReach <- reach
                            | KeeperSave.CanReach(_, _, _, required, _) when Double.IsNaN f.ReactedAt ->
                                f.ReactedAt <- elapsed
                                f.FirstRequired <- required
                                f.FirstReach <- nan
                            | _ -> ()

                    f.PrevX <- x
                    f.PrevY <- y
                    f.PrevZ <- z
                elif not f.Resolved && f.LostAt.IsNone then
                    f.LostAt <- Some now

                // A shot's events are applied one step after the ball loses its trajectory, so the flight waits
                // this long for its resolution before it is judged unresolved.
                let expired =
                    match f.LostAt with
                    | Some lost -> now - lost > int64 system.Clock.SubTicksPerSecond
                    | None -> false

                let superseded =
                    not (isStrike ball f.Key)
                    && (match ball.Trajectory with
                        | Some(TrajectoryIntent.Struck _) -> true
                        | _ -> false)

                if f.Resolved || expired || superseded then
                    current <- None
                    finish f
            | None -> ()

            match current, ball.Trajectory, ball.Impulse with
            | None, Some(TrajectoryIntent.Struck(shooter, speed, _, _)), Some impulse ->
                match MatchWorld.sideOfPlayer ctx shooter with
                | ValueSome attacker ->
                    let defender = MatchWorld.oppOf attacker
                    let team = MatchWorld.team world defender

                    match team.GoalkeeperSlot with
                    | Some slot when slot >= 0 && slot < team.RosterIds.Length ->
                        let goalX = float (MatchMath.ownGoalX defender)
                        let keeperX = float (MatchWorld.posX team.Frame slot)
                        let x = float ball.Position.X
                        let y = float ball.Position.Y
                        let _ky = float (MatchWorld.posY team.Frame slot)
                        let along = (keeperX - goalX) / (x - goalX)
                        let _lineY = y * along

                        current <-
                            Some
                                { Key = int64 (SimTick.value impulse.ContactTick)
                                  StrikeTick = int64 (SimTick.value impulse.ContactTick)
                                  Context =
                                    sprintf
                                        "%A%s%s"
                                        impulse.StrikeKind
                                        (if impulse.RestartId.IsSome then "/restart" else "")
                                        (if int64 world.State.Tick - lastSave < 3L * int64 perSecond then
                                             "/rebound"
                                         else
                                             "")
                                  Shooter = shooter
                                  Attacker = attacker
                                  Keeper = team.RosterIds[slot]
                                  KeeperSlot = slot
                                  GoalX = goalX
                                  StrikeX = x
                                  StrikeY = y
                                  Speed = float speed
                                  KeeperDistance = abs (keeperX - goalX)
                                  PrevX = x
                                  PrevY = y
                                  PrevZ = float ball.Position.Z + float ball.Radius
                                  Decision = KeeperSave.NotCrossing
                                  ReactedAt = nan
                                  FirstRequired = nan
                                  FirstReach = nan
                                  Crossed = false
                                  CrossSeconds = nan
                                  CrossY = nan
                                  CrossZ = nan
                                  KeeperY = nan
                                  Dived = false
                                  HandContact = false
                                  Scored = false
                                  Saved = false
                                  ShotOnTarget = false
                                  Resolved = false
                                  LostAt = None }
                    | _ -> ()
                | ValueNone -> ()
            | _ -> ()

    let private median (values: float list) =
        match List.sort values with
        | [] -> nan
        | sorted ->
            let arr = Array.ofList sorted
            let n = arr.Length

            if n % 2 = 1 then
                arr[n / 2]
            else
                (arr[n / 2 - 1] + arr[n / 2]) / 2.0

    let private percentile90 (values: float list) =
        match List.sort values with
        | [] -> nan
        | sorted ->
            let arr = Array.ofList sorted
            arr[min (arr.Length - 1) (int (ceil (0.9 * float arr.Length)) - 1)]

    /// Distances and times that a shot never produced (no crossing, no decision) are left out, not counted as zero.
    let private finite (values: float seq) : float list =
        values |> Seq.filter (fun v -> not (Double.IsNaN v)) |> List.ofSeq

    let private traceMatch (cfg: BalanceConfig) (seed: uint64) : Tracer =
        let tracer = Tracer(cfg, seed)

        SimulatorRunner.runObservedOn false cfg seed (fun world events -> tracer.Observe(world, events))
        |> ignore

        tracer

    /// Shots on target of N corpus matches, by what decided them, and by distance and crossing height.
    let run (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        printfn "keepers: %d corpus matches, seeds from %d step 1013" n seedBase

        let seeds = [| for i in 0 .. (n - 1) -> seedBase + uint64 i * 1013UL |]
        let tracers = seeds |> Array.Parallel.map (traceMatch cfg)
        let shots = tracers |> Array.collect (fun t -> t.Traces.ToArray())
        let goals = tracers |> Array.sumBy _.Goals
        let saves = tracers |> Array.sumBy _.Saves
        let untracked = tracers |> Array.sumBy _.Untracked
        let total = shots.Length

        let share (k: int) =
            if total = 0 then nan else 100.0 * float k / float total

        let perMatch (k: int) = float k / float n

        let stopped = shots |> Array.filter _.Stopped |> Array.length
        let scored = shots |> Array.filter _.Scored |> Array.length

        printfn "shots on target per match %.2f (%d in total)" (perMatch total) total
        printfn "goals per match %.2f (band 2.3..3.0)" (perMatch goals)
        printfn "saves per match %.2f (Save events; %d on the traced shots)" (perMatch saves) stopped
        printfn "keeper save share of shots on target %.3f (band 0.62..0.75)" (float stopped / float (max 1 total))
        printfn "goal share of shots on target %.3f" (float scored / float (max 1 total))
        printfn "on-target shot events without a traced strike: %d" untracked
        printfn ""

        printfn "outcome of shots on target (share of traced shots):"

        let bucketRows =
            [ "(a) keeper outside his area", Outside
              "(b) still reacting at the crossing", Reacting
              "(c) out of reach at the decision", Unreachable
              "(d) dived, no hand contact", DivedNoHand
              "(e) hand contact, ball still went in", ParryGoal
              "(f) saved / held", Stopped
              "(g) other", Other ]

        for label, bucket in bucketRows do
            let rs = shots |> Array.filter (fun s -> s.Bucket = bucket)

            let detail =
                match bucket with
                | Unreachable ->
                    sprintf
                        "\n        last decision: required median %.2f m, reach median %.2f m\n        first decision after reacting: required median %.2f m, reach median %.2f m (n %d)"
                        (median (rs |> Array.map _.Required |> finite))
                        (median (rs |> Array.map _.Reach |> finite))
                        (median (rs |> Array.map _.FirstRequired |> finite))
                        (median (rs |> Array.map _.FirstReach |> finite))
                        (rs |> Array.filter (fun s -> not (Double.IsNaN s.FirstReach)) |> Array.length)
                | Reacting ->
                    let geo = rs |> Array.map _.GeoRequired |> finite
                    let inArm = geo |> List.filter (fun g -> g <= 0.75) |> List.length

                    sprintf
                        "\n        flight to his plane median %.2f s; distance to the crossing from his shoulder median %.2f m, p90 %.2f m; within arm reach %d of %d"
                        (median (rs |> Array.map _.CrossSeconds |> finite))
                        (median geo)
                        (percentile90 geo)
                        inArm
                        rs.Length
                | _ -> ""

            printfn "  %-38s %5d  %6.1f%%%s" label rs.Length (share rs.Length) detail

        let reacted = shots |> Array.map _.ReactedAt |> finite
        let flights = shots |> Array.map _.CrossSeconds |> finite

        printfn
            "reaction ends at median %.2f s after the strike; flight to his plane median %.2f s, p90 %.2f s"
            (median reacted)
            (median flights)
            (percentile90 flights)

        printfn ""
        printfn "by shot distance (goal %% and save %% of the shots in each band):"

        let distanceBands =
            [ "< 11 m", 0.0, 11.0
              "11-18 m", 11.0, 18.0
              "18-25 m", 18.0, 25.0
              "> 25 m", 25.0, infinity ]

        for label, lo, hi in distanceBands do
            let rs = shots |> Array.filter (fun s -> s.Distance >= lo && s.Distance < hi)
            let k = rs.Length

            let pct (f: Trace -> bool) =
                100.0 * float (rs |> Array.filter f |> Array.length) / float (max 1 k)

            printfn "  %-10s n %5d  goal %5.1f%%  save %5.1f%%" label k (pct _.Scored) (pct _.Stopped)

        printfn ""
        printfn "by crossing height |y| (goal %% and save %% of the shots in each band):"

        let widthBands =
            [ "< 1 m", 0.0, 1.0
              "1-2 m", 1.0, 2.0
              "2-3 m", 2.0, 3.0
              "> 3 m", 3.0, infinity ]

        for label, lo, hi in widthBands do
            let rs = shots |> Array.filter (fun s -> s.CrossAbsY >= lo && s.CrossAbsY < hi)
            let k = rs.Length

            let pct (f: Trace -> bool) =
                100.0 * float (rs |> Array.filter f |> Array.length) / float (max 1 k)

            printfn "  %-10s n %5d  goal %5.1f%%  save %5.1f%%" label k (pct _.Scored) (pct _.Stopped)

        let straight = shots |> Array.filter _.Straight
        let straightSaved = straight |> Array.filter _.Stopped |> Array.length

        printfn ""

        printfn
            "straight at the keeper (|y - keeper y| < 1 m): n %d, save %.1f%%"
            straight.Length
            (100.0 * float straightSaved / float (max 1 straight.Length))

        let distances = shots |> Array.map (fun s -> s.KeeperDistance) |> List.ofArray
        let speeds = shots |> Array.map (fun s -> s.Speed) |> List.ofArray

        printfn
            "keeper distance from his goal line at the strike: median %.2f m, p90 %.2f m"
            (median distances)
            (percentile90 distances)

        printfn "shot speed at the strike: median %.2f m/s, p90 %.2f m/s" (median speeds) (percentile90 speeds)
        // Where the shots come from decides how much time the keeper has: a shot struck inside 5 m of the goal
        // centre crosses his plane in about 0.1 s, before any reaction could end.
        let share (xs: float[]) (edges: float list) =
            edges
            |> List.pairwise
            |> List.map (fun (lo, hi) ->
                let k = xs |> Array.filter (fun v -> v >= lo && v < hi) |> Array.length
                sprintf "%g-%g m %.1f%%" lo hi (100.0 * float k / float (max 1 xs.Length)))
            |> String.concat ", "

        printfn
            "shots on target by distance from the goal centre: %s"
            (share (shots |> Array.map _.Distance) [ 0.0; 5.0; 11.0; 18.0; 25.0; 1000.0 ])

        let flights = shots |> Array.map _.CrossSeconds |> finite |> Array.ofList
        printfn "time from the strike to his plane: %s" (share flights [ 0.0; 0.15; 0.3; 0.5; 0.8; 1000.0 ])

        let near = shots |> Array.filter (fun s -> s.Distance < 5.0)
        printfn "shots within 5 m of the goal centre: %d, by strike and context:" near.Length

        for key, count in near |> Array.countBy _.Context |> Array.sortByDescending snd do
            printfn "  %-24s %d" key count
