namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open FootballEngine.Core.Match

/// CLI: see `usage`. Every command accepts `--set Path.Field=value` overrides and `--heldout` seeds.
module Program =

    let seedBase = 42UL

    /// `--seed-base B` moves the corpus seeds; the value after the flag is not a count.
    let private seedBaseArg (args: string list) : uint64 =
        match List.tryFindIndex ((=) "--seed-base") args with
        | Some index -> uint64 (List.item (index + 1) args)
        | None -> seedBase

    /// The first argument that is a number and not the value of `--seed-base`.
    let private countArg (args: string list) (fallback: int) : int =
        args
        |> List.indexed
        |> List.filter (fun (index, arg) ->
            arg <> "--seed-base"
            && not (index > 0 && List.item (index - 1) args = "--seed-base"))
        |> List.tryPick (fun (_, arg) ->
            match Int32.TryParse arg with
            | true, value -> Some value
            | _ -> None)
        |> Option.defaultValue fallback

    let private defaultArgs (args: string list) (def: string list) = if args.IsEmpty then def else args

    /// Where fouls, corners and offsides come from: counts per cause, averaged over `n` matches.
    /// Rival-manager moves per match on the corpus, where every side is autonomous: how often and when coaches act.
    let shiftsCmd (n: int) (cfg: BalanceConfig) =
        let causes = System.Collections.Generic.List<string>()
        let signals = System.Collections.Generic.List<string>()

        let rows =
            [| for i in 0 .. n - 1 -> 42UL + uint64 i * 1013UL |]
            |> Array.Parallel.map (fun seed ->
                let outcome =
                    SimulatorRunner.runContext (SimulatorRunner.corpusContext cfg seed) seed

                let moves =
                    outcome.Events
                    |> List.choose (fun ev ->
                        match ev.Data with
                        | EventData.ManagerShift(side, shift) ->
                            Some(side, shift, int ev.Tick / int SimulationClock.minuteSubticks)
                        | _ -> None)

                let reds =
                    outcome.Events
                    |> List.choose (fun ev ->
                        match ev.Data with
                        | EventData.RedCardIssued player -> Some player
                        | _ -> None)

                let reds = reds.Length, (reds |> List.distinct |> List.length)

                for ev in outcome.Events do
                    let key =
                        match ev.Data with
                        | EventData.ManagerAnswer(_, answer, _) -> Some $"answer {answer}"
                        | EventData.DefenderBeaten _ -> Some "defender beaten"
                        | EventData.ConditionCritical _ -> Some "player exhausted"
                        | EventData.Misread _ -> Some "pass through a man misplaced"
                        | EventData.Dribble(_, true, _, _) -> Some "dribble won"
                        | _ -> None

                    key |> Option.iter (fun key -> lock signals (fun () -> signals.Add key))

                // Severity of the foul behind each dismissal: the last foul the dismissed player committed before it.
                for red in outcome.Events do
                    match red.Data with
                    | EventData.RedCardIssued player ->
                        outcome.Events
                        |> List.filter (fun ev -> ev.Tick <= red.Tick)
                        |> List.choose (fun ev ->
                            match ev.Data with
                            | EventData.Foul(fouler, _, severity, _, _) when fouler = player ->
                                Some(sprintf "%A" severity)
                            | _ -> None)
                        |> List.tryLast
                        |> Option.iter (fun severity -> lock causes (fun () -> causes.Add severity))
                    | _ -> ()

                seed, outcome.Final.State.HomeScore, outcome.Final.State.AwayScore, moves, reds)

        for seed, h, a, moves, _ in rows do
            let text =
                moves
                |> List.map (fun (side, shift, minute) -> sprintf "%A:%A@%d" side shift minute)
                |> String.concat " "

            printfn "seed %d  %d-%d  %s" seed h a text

        let all = rows |> Array.collect (fun (_, _, _, moves, _) -> Array.ofList moves)
        printfn "moves/match %.2f" (float all.Length / float n)
        printfn "red cards/match %.2f" (float (rows |> Array.sumBy (fun (_, _, _, _, (reds, _)) -> reds)) / float n)

        printfn
            "players sent off/match %.2f"
            (float (rows |> Array.sumBy (fun (_, _, _, _, (_, players)) -> players))
             / float n)

        for severity, count in causes |> Seq.countBy id do
            printfn "  dismissal after %s foul: %d" severity count

        for shift, count in all |> Array.countBy (fun (_, shift, _) -> shift) do
            printfn "  %A %d" shift count

        printfn "signals and answers per match"

        for signal, count in signals |> Seq.countBy id |> Seq.sort do
            printfn "  %-40s %.2f" signal (float count / float n)

    let diagnoseCmd (n: int) (cfg: BalanceConfig) =
        let counts = System.Collections.Concurrent.ConcurrentDictionary<string, int>()

        let add key =
            counts.AddOrUpdate(key, 1, fun _ v -> v + 1) |> ignore

        [| for i in 0 .. n - 1 -> 42UL + uint64 i * 1013UL |]
        |> Array.Parallel.iter (fun seed ->
            let mutable lastContact = "none"
            let mutable lastBall = "none"
            let mutable dived = false
            let mutable shotTick = 0
            let mutable shotZone = ""
            let guards = System.Collections.Generic.HashSet<string>()

            let sctx =
                { Ctx = SimulatorRunner.corpusContext cfg seed
                  Clock = SimulationClock.defaultClock }

            SimulatorRunner.runObserved cfg seed (fun world events ->
                // The keeper's first decision once he has reacted to each shot, so a goal without a dive names
                // what kept him still.
                let ball = world.State.Ball

                match ball.Trajectory with
                | Some(TrajectoryIntent.Struck(shooter, _, _, _)) when guards.Count = 0 ->
                    let side =
                        if Array.contains shooter world.Home.RosterIds then
                            ClubSide.Away
                        else
                            ClubSide.Home

                    match KeeperSave.assess sctx world side with
                    | KeeperSave.NotAShotAtHim
                    | KeeperSave.StillReacting _ -> ()
                    | KeeperSave.OutOfReach(required, reach, seconds) ->
                        guards.Add
                            $"out of reach by<{0.5 * ceil ((required - reach) / 0.5)}m left<{0.1 * ceil (seconds / 0.1)}s"
                        |> ignore
                    | KeeperSave.CanReach _ -> guards.Add "can reach" |> ignore
                    | other -> guards.Add $"{other}" |> ignore
                | _ -> ()

                for event in events do
                    match event.Data with
                    | EventData.PhysicalContact record ->
                        let kind =
                            match record.ActionKind with
                            | ValueSome actionKind -> string actionKind
                            | ValueNone -> "noAction"

                        lastContact <- $"{kind} {record.SurfaceA}->{record.SurfaceB} ball={record.BallTouched}"
                        add $"contact {lastContact}"

                        if record.BallTouched then
                            let speed =
                                sqrt (
                                    float record.RelativeVelocityX ** 2.0
                                    + float record.RelativeVelocityY ** 2.0
                                    + float record.RelativeVelocityZ ** 2.0
                                )

                            let line = float (Pitch.HalfLength - abs record.PointX)
                            lastBall <- $"contact {kind}"

                            if kind = "ContactTrap" then
                                lastBall <-
                                    $"contact ContactTrap speed>{5.0 * floor (speed / 5.0)} line<{5.0 * ceil (line / 5.0)}m z>{0.5 * floor (float record.PointZ / 0.5)}"
                    | EventData.Foul(_, _, severity, _, _) -> add $"foul {severity} after {lastContact}"
                    | EventData.Card(_, card) -> add $"card {card}"
                    | EventData.FootContact(actor, _, kind, x, y, _) ->
                        if kind = FootTouchKind.Kick StrikeKind.Shot then
                            dived <- false
                            shotTick <- int event.Tick
                            guards.Clear()

                            let distance =
                                sqrt ((float Pitch.HalfLength - abs (float x)) ** 2.0 + float y ** 2.0)

                            let zone =
                                if distance < 6.0 then "a <6m"
                                elif distance < 11.0 then "b 6-11m"
                                elif distance < 16.5 then "c 11-16.5m"
                                elif distance < 25.0 then "d 16.5-25m"
                                else "e 25m+"

                            add $"shot from {zone}"
                            shotZone <- zone

                        let team =
                            if Array.contains actor world.Home.RosterIds then
                                "home"
                            else
                                "away"

                        lastBall <-
                            $"touch {kind} by {team} line<{5.0 * ceil (float (Pitch.HalfLength - abs x) / 5.0)}m"
                    | EventData.Shot _ ->
                        lastBall <- "shot"
                        add "keeper: shot"
                    | EventData.KeeperDive _ ->
                        dived <- true
                        add "keeper: dive"
                    | EventData.Save _ ->
                        lastBall <- "save"
                        add "keeper: save"
                    | EventData.Goal _ ->
                        let _spin = abs (float world.State.Ball.Spin.Z)

                        let _speed =
                            sqrt (
                                float world.State.Ball.Position.Vx ** 2.0
                                + float world.State.Ball.Position.Vy ** 2.0
                            )

                        let flight = float (int event.Tick - shotTick) / 40.0

                        let keeperState =
                            match event.Data with
                            | EventData.Goal(scorer, _, _, _) ->
                                let defending = MatchWorld.team world (MatchWorld.oppOf scorer)

                                match defending.GoalkeeperSlot with
                                | Some gk ->
                                    let x = float (MatchWorld.posX defending.Frame gk)
                                    let line = abs (float (MatchMath.ownGoalX (MatchWorld.oppOf scorer)) - x)
                                    let y = float (MatchWorld.posY defending.Frame gk)
                                    let lateral = abs (float world.State.Ball.Position.Y - y)
                                    $"keeper {5.0 * floor (line / 5.0)}m off line lateral<{0.5 * ceil (lateral / 0.5)} z<{0.5 * ceil (float world.State.Ball.Position.Z / 0.5)}"
                                | None -> "no keeper"
                            | _ -> ""

                        add
                            $"keeper: goal after {lastBall} dived={dived} flight<{0.25 * ceil (flight / 0.25)}s {keeperState}"

                        let seen = guards |> Seq.sort |> String.concat ", "
                        add $"keeper: goal guards {seen}"
                        add $"goal from {shotZone}"
                    | EventData.CrossAttempt _ -> lastBall <- "cross"
                    | EventData.Woodwork(_, part, x, _, z) ->
                        let behind = abs (float x) > float Pitch.HalfLength
                        add $"woodwork {part} after {lastBall} behind={behind} z<{0.5 * ceil (float z / 0.5)}"
                        lastBall <- "woodwork"
                    | EventData.Interception _ -> lastBall <- "interception"
                    | EventData.SetPiece(kind, side) -> add $"setpiece {kind} for {side} after {lastBall}"
                    | EventData.Offside _ -> add "offside"
                    | _ -> ())
            |> ignore)

        // A few concrete cases of a team passing the ball out over its own goal line, with the receiver's state.
        let examples = System.Collections.Concurrent.ConcurrentBag<string>()

        [| 42UL; 1055UL |]
        |> Array.Parallel.iter (fun seed ->
            let mutable pass = ""
            let mutable passer = None
            let mutable receiverId = None
            let mutable closest = System.Double.MaxValue
            let mutable closestAt = ""
            let mutable gateAt = -1
            let mutable atGate = ""

            SimulatorRunner.runObserved cfg seed (fun world events ->
                let describe (receiver: PlayerId) =
                    let side =
                        if Array.contains receiver world.Home.RosterIds then
                            ClubSide.Home
                        else
                            ClubSide.Away

                    let team = MatchWorld.team world side
                    let slot = Array.findIndex ((=) receiver) team.RosterIds
                    let f = team.Frame
                    $"recv {side} slot {slot} at ({f.PosX[slot]:F1},{f.PosY[slot]:F1}) v ({f.VelX[slot]:F1},{f.VelY[slot]:F1}) intent {f.Intent.Kind[slot]}"

                match receiverId with
                | Some(r: PlayerId) when passer.IsSome ->
                    let side =
                        if Array.contains r world.Home.RosterIds then
                            ClubSide.Home
                        else
                            ClubSide.Away

                    let team = MatchWorld.team world side
                    let slot = Array.findIndex ((=) r) team.RosterIds
                    let b = world.State.Ball.Position

                    let d =
                        sqrt (
                            (float b.X - float team.Frame.PosX[slot]) ** 2.0
                            + (float b.Y - float team.Frame.PosY[slot]) ** 2.0
                        )

                    if int world.State.Tick = gateAt then
                        let f = team.Frame

                        atGate <-
                            $"at gate ball ({b.X:F1},{b.Y:F1}) recv ({f.PosX[slot]:F1},{f.PosY[slot]:F1}) v ({f.VelX[slot]:F1},{f.VelY[slot]:F1}) intent {f.Intent.Kind[slot]} -> ({f.Intent.TargetX[slot]:F1},{f.Intent.TargetY[slot]:F1})"

                    if d < closest then
                        closest <- d

                        closestAt <-
                            $"closest {d:F2} m at t{world.State.Tick} ball z {b.Z:F2} speed {sqrt (float b.Vx ** 2.0 + float b.Vy ** 2.0):F1} control {world.State.Ball.Control} action {team.Frame.ContactActions[slot] |> ValueOption.map (fun a -> a.Kind, a.Phase)} status {team.Frame.ContactState[slot].Status}"
                | _ -> ()

                for event in events do
                    match event.Data with
                    | EventData.FootContact(actor, _, FootTouchKind.Kick StrikeKind.Pass, x, y, _) ->
                        let ball = world.State.Ball
                        passer <- Some actor
                        closest <- System.Double.MaxValue

                        gateAt <-
                            (match ball.ArrivalGate with
                             | Some g -> int g
                             | None -> -1)

                        atGate <- ""

                        let target =
                            ball.Impulse
                            |> Option.bind _.IntendedTarget
                            |> Option.map (fun t -> $"({t.X:F1},{t.Y:F1})")

                        pass <- $"target {target} gate +{gateAt - int event.Tick} "

                        receiverId <-
                            match ball.Trajectory with
                            | Some(TrajectoryIntent.Aimed(_, receiver, _)) -> Some receiver
                            | _ -> None

                        pass <-
                            pass
                            + match ball.Trajectory with
                              | Some(TrajectoryIntent.Aimed(_, receiver, _)) ->
                                  $"t{event.Tick} pass from ({x:F1},{y:F1}) v ({ball.Position.Vx:F1},{ball.Position.Vy:F1}) {describe receiver}"
                              | other -> $"t{event.Tick} pass from ({x:F1},{y:F1}) trajectory {other}"
                    | EventData.FootContact _
                    | EventData.PhysicalContact _ -> passer <- None
                    | EventData.SetPiece(SetPieceKind.Corner, side) when passer.IsSome ->
                        examples.Add $"seed {seed} corner t{event.Tick} for {side} | {pass} | {closestAt} | {atGate}"
                        passer <- None
                    | _ -> ())
            |> ignore)

        for line in examples |> Seq.truncate 12 do
            printfn "%s" line

        for KeyValue(key, value) in counts |> Seq.sortBy (fun kv -> kv.Key) do
            printfn "%7.2f  %s" (float value / float n) key

    /// Tuning seeds start at 42; held-out seeds 1..n are never tuned on, so they judge whether a change generalises.
    let private seedsFor heldOut n =
        if heldOut then
            [| for i in 1..n -> uint64 i |]
        else
            [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]

    let private sweepCmd (cfg: BalanceConfig) (path: string) (values: string list) (seeds: uint64[]) =
        printfn "sweep %s over %d matches per value" path seeds.Length

        printfn
            "  %-10s %6s %6s %6s %6s %6s %6s %6s %6s"
            "value"
            "goals"
            "shots"
            "conv%"
            "save%"
            "pass%"
            "fouls"
            "yellow"
            "corner"

        // All values run at once: a sweep is as slow as its slowest value, not the sum of them.
        let results =
            values
            |> List.toArray
            |> Array.Parallel.map (fun value ->
                let checkedVariant =
                    Overrides.apply cfg $"{path}={value}"
                    |> Result.bind (fun variant ->
                        ConfigValidation.validateAll variant
                        |> Result.map (fun () -> variant)
                        |> Result.mapError (fun errors -> "rejected: " + String.concat "; " errors))

                value, checkedVariant |> Result.map (fun variant -> Report.run variant seeds))

        for value, result in results do
            match result with
            | Error e -> printfn "  %-10s %s" value e
            | Ok runs ->
                let mean f =
                    runs |> List.averageBy (fun (r: Report.MatchRun) -> f r)

                let count key (r: Report.MatchRun) =
                    match r.Counts.TryGetValue key with
                    | true, v -> v
                    | _ -> 0.0

                let goals, shots = mean (count "goals"), mean (count "shots")
                let saves, onTarget = mean (count "saves"), mean (count "on target")

                printfn
                    "  %-10s %6.1f %6.1f %6.1f %6.1f %6.1f %6.1f %6.1f %6.1f"
                    value
                    goals
                    shots
                    (100.0 * goals / max 1.0 shots)
                    (100.0 * saves / max 1.0 onTarget)
                    (mean (fun r -> r.Metrics.PassPct))
                    (mean (fun r -> r.Metrics.Fouls))
                    (mean (fun r -> r.Metrics.Yellows))
                    (mean (fun r -> r.Metrics.Corners))

    /// Wall time per system over one match: where a slow balance loop actually spends its time. With cognition
    /// on its own thread the per-system times overlap, so only the wall time says what the match costs.
    let private profileCmd
        (ownThread: bool)
        (warm: int)
        (cfg: BalanceConfig)
        (seed: uint64)
        (budgetPath: string option)
        : int =
        let names = Scheduler.systems |> List.map _.Name |> Array.ofList
        // One slot per system: cognition's systems are timed on its own thread, so no slot is shared.
        let timeOf = Array.zeroCreate<int64> names.Length
        let callsOf = Array.zeroCreate<int> names.Length
        let bytesOf = Array.zeroCreate<int64> names.Length

        let timed =
            Scheduler.systems
            |> List.mapi (fun index spec ->
                { spec with
                    Step =
                        fun ctx rng world buffer ->
                            let allocated = System.GC.GetAllocatedBytesForCurrentThread()
                            let start = System.Diagnostics.Stopwatch.GetTimestamp()
                            let result = spec.Step ctx rng world buffer

                            bytesOf[index] <-
                                bytesOf[index] + System.GC.GetAllocatedBytesForCurrentThread() - allocated

                            timeOf[index] <- timeOf[index] + System.Diagnostics.Stopwatch.GetTimestamp() - start
                            callsOf[index] <- callsOf[index] + 1
                            result })

        // The first match of a process pays tiering and PGO; warm runs keep that noise out of the measured match.
        for run in 1..warm do
            let clock = System.Diagnostics.Stopwatch.StartNew()
            SimulatorRunner.runWith ownThread timed cfg seed |> ignore
            printfn "warm-up %d: %.0f ms" run clock.Elapsed.TotalMilliseconds

        System.Array.Clear timeOf
        System.Array.Clear callsOf
        System.Array.Clear bytesOf
        let allocatedBefore = System.GC.GetTotalAllocatedBytes true
        let pauseBefore = System.GC.GetTotalPauseDuration()

        let gen0, gen1, gen2 =
            System.GC.CollectionCount 0, System.GC.CollectionCount 1, System.GC.CollectionCount 2

        let total = System.Diagnostics.Stopwatch.StartNew()
        let ticks = SimulatorRunner.runWith ownThread timed cfg seed
        total.Stop()
        let timers = System.Collections.Generic.Dictionary<string, int64>()
        let calls = System.Collections.Generic.Dictionary<string, int>()
        let bytes = System.Collections.Generic.Dictionary<string, int64>()

        for index, name in Array.indexed names do
            timers[name] <- timeOf[index]
            calls[name] <- callsOf[index]
            bytes[name] <- bytesOf[index]

        printfn
            "allocated: %.0f MB in the measured match"
            (float (System.GC.GetTotalAllocatedBytes true - allocatedBefore) / 1e6)

        printfn
            "gc: %.0f ms paused, collections gen0 %d gen1 %d gen2 %d"
            (System.GC.GetTotalPauseDuration() - pauseBefore).TotalMilliseconds
            (System.GC.CollectionCount 0 - gen0)
            (System.GC.CollectionCount 1 - gen1)
            (System.GC.CollectionCount 2 - gen2)

        let ms (t: int64) =
            float t * 1000.0 / float System.Diagnostics.Stopwatch.Frequency

        let systemsMs = timers.Values |> Seq.sumBy ms

        printfn
            "one match: %.0f ms wall, %d ticks, %.1f us/tick; systems %.0f ms, stepper and rest %.0f ms"
            total.Elapsed.TotalMilliseconds
            ticks
            (total.Elapsed.TotalMilliseconds * 1000.0 / float ticks)
            systemsMs
            (total.Elapsed.TotalMilliseconds - systemsMs)

        for KeyValue(name, t) in timers |> Seq.sortByDescending (fun kv -> kv.Value) do
            printfn
                "  %-24s %8.0f ms %5.1f %%  %7d calls %8.0f MB"
                name
                (ms t)
                (100.0 * ms t / total.Elapsed.TotalMilliseconds)
                calls[name]
                (float bytes[name] / 1e6)

        match budgetPath with
        | None -> 0
        | Some path ->
            // Allocation is the same on every machine for one seed and one build, so it is gated per system;
            // wall time depends on the machine and its load, so only the whole match is held to a budget.
            let budget =
                System.IO.File.ReadAllLines path
                |> Array.map (fun line -> line.Trim())
                |> Array.filter (fun line -> line <> "" && not (line.StartsWith "#"))
                |> Array.map (fun line ->
                    let parts = line.Split(' ', System.StringSplitOptions.RemoveEmptyEntries)
                    parts[0], float parts[1])

            let violations =
                [ for name, limit in budget do
                      if name = "wall-ms" then
                          if total.Elapsed.TotalMilliseconds > limit then
                              yield sprintf "wall %.0f ms > %.0f ms" total.Elapsed.TotalMilliseconds limit
                      else
                          match bytes.TryGetValue name with
                          | true, allocated when float allocated / 1e6 > limit ->
                              yield sprintf "%s allocates %.1f MB > %.1f MB" name (float allocated / 1e6) limit
                          | true, _ -> ()
                          | false, _ -> yield sprintf "%s is in the budget but not in the schedule" name ]

            for violation in violations do
                printfn "OVER BUDGET: %s" violation

            if violations.IsEmpty then
                printfn "within budget (%s)" path
                0
            else
                1

    /// Uninstrumented time of `matches` warm matches, one after another. One match is no measure of a change that alters
    /// play: its seed then plays another match, up to 5 % longer or busier than the last.
    let private benchCmd (ownThread: bool) (cfg: BalanceConfig) (seed: uint64) (matches: int) : int =
        for warm in 0UL .. 1UL do
            SimulatorRunner.runWith ownThread Scheduler.systems cfg (seed + warm) |> ignore

        let allocatedBefore = System.GC.GetTotalAllocatedBytes true
        let mutable ticks = 0
        let times = Array.zeroCreate<float> matches

        for index = 0 to matches - 1 do
            let sw = System.Diagnostics.Stopwatch.StartNew()

            ticks <-
                ticks
                + SimulatorRunner.runWith ownThread Scheduler.systems cfg (seed + uint64 index)

            times[index] <- sw.Elapsed.TotalMilliseconds

        let allocatedMb =
            float (System.GC.GetTotalAllocatedBytes true - allocatedBefore) / 1e6

        let median = Array.sort times |> Array.item (matches / 2)

        // The median: one match in ten carries a collection or a method compiled again, and it moved the mean by 3 %.
        printfn
            "bench (ownThread=%b): %.0f ms a match, median of %d (%.0f to %.0f), %d ticks, %.2f us/tick, %.1f MB allocated"
            ownThread
            median
            matches
            (Array.min times)
            (Array.max times)
            (ticks / matches)
            (Array.sum times * 1000.0 / float ticks)
            (allocatedMb / float matches)

        0

    /// One FNV-1a hash over every applied event of each seed's match: an optimisation must leave it unchanged.
    /// One match's state, bit for bit: every tick the ball and every active body, and every event in full.
    /// Two machines' traces of the same seed first differ where their arithmetic does.
    /// Every number reachable from `value`, folded bit for bit: two machines that built the same object print the same.
    let private fingerprint (value: obj) =
        let seen = HashSet<obj>(HashIdentity.Reference)
        let mutable h = 14695981039346656037UL
        let mix (x: uint64) = h <- (h ^^^ x) * 1099511628211UL

        let rec walk (depth: int) (v: obj) =
            match v with
            | null -> mix 0UL
            | :? float as x -> mix (uint64 (BitConverter.DoubleToInt64Bits x))
            | :? float32 as x -> mix (uint64 (BitConverter.SingleToInt32Bits x))
            | :? int as x -> mix (uint64 x)
            | :? int64 as x -> mix (uint64 x)
            | :? uint64 as x -> mix x
            | :? bool as x -> mix (if x then 1UL else 0UL)
            | :? string as x ->
                for c in x do
                    mix (uint64 c)
            | _ when depth > 10 -> ()
            | :? Collections.IEnumerable as xs ->
                if seen.Add v then
                    for x in xs do
                        walk (depth + 1) x
            | _ ->
                let t = v.GetType()

                if t.IsPrimitive || t.IsEnum then
                    mix (uint64 (Convert.ToInt64 v))
                elif t.IsValueType || seen.Add v then
                    for p in t.GetProperties(Reflection.BindingFlags.Public ||| Reflection.BindingFlags.Instance) do
                        if p.GetIndexParameters().Length = 0 then
                            match
                                (try
                                    Some(p.GetValue v)
                                 with _ ->
                                     None)
                            with
                            | Some x -> walk (depth + 1) x
                            | None -> ()

        walk 0 value
        h

    let private traceCmd (ownThread: bool) (cfg: BalanceConfig) (seed: uint64) =
        let bits (x: float) = BitConverter.DoubleToInt64Bits x
        let ctx = SimulatorRunner.corpusContext cfg seed

        for side in MatchWorld.sides do
            let profiles = (MatchWorld.lineup ctx side).Profiles

            for slot = 0 to profiles.Length - 1 do
                printfn "p %A %d %016x" side slot (fingerprint (box profiles[slot]))

        for p in ctx.GetType().GetProperties() do
            match
                (try
                    Some(p.GetValue ctx)
                 with _ ->
                     None)
            with
            | Some v -> printfn "c %s %016x" p.Name (fingerprint v)
            | None -> ()

        let observe (world: World) (events: MatchEvent seq) =
            let tick = int world.State.Tick

            do
                let ball = world.State.Ball
                let mutable bodies = 14695981039346656037UL

                for side in MatchWorld.sides do
                    let frame = (MatchWorld.team world side).Frame
                    let active = MatchWorld.activeSlots frame

                    for i = 0 to active.Length - 1 do
                        bodies <-
                            (bodies ^^^ uint64 (bits (float (MatchWorld.posX frame active[i]))))
                            * 1099511628211UL

                        bodies <-
                            (bodies ^^^ uint64 (bits (float (MatchWorld.posY frame active[i]))))
                            * 1099511628211UL

                printfn
                    "t %d ball %016x %016x %016x v %016x %016x %016x w %016x %016x %016x bodies %016x"
                    tick
                    (bits (float ball.Position.X))
                    (bits (float ball.Position.Y))
                    (bits (float ball.Position.Z))
                    (bits (float ball.Position.Vx))
                    (bits (float ball.Position.Vy))
                    (bits (float ball.Position.Vz))
                    (bits (float ball.Spin.X))
                    (bits (float ball.Spin.Y))
                    (bits (float ball.Spin.Z))
                    bodies

            for event in events do
                let (EventId id) = MatchEvent.id event
                let text = (sprintf "%A" event.Data).Replace('\n', ' ')
                printfn "e %d %016x %s" tick id (text.Substring(0, min 160 text.Length))

        let session =
            match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
            | Ok session -> session
            | Error error -> failwithf "match session rejected: %A" error

        if ownThread then
            MatchSession.runCognitionOnOwnThread session

        while session.World.State.Flow <> MatchFlow.MatchEnded do
            match MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session with
            | Ok advance -> observe session.World advance.Events
            | Error error -> failwithf "match did not finish: %A" error

        MatchSession.releaseCognition session

    let private hashCmd (ownThread: bool) (cfg: BalanceConfig) (seeds: uint64[]) =
        let digest seed =
            let mutable hash = 14695981039346656037UL
            let mutable count = 0

            let outcome =
                let ctx = SimulatorRunner.corpusContext cfg seed

                match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
                | Error error -> failwithf "match session rejected: %A" error
                | Ok session ->
                    if ownThread then
                        MatchSession.runCognitionOnOwnThread session

                    match MatchSession.finish session with
                    | Ok outcome -> outcome
                    | Error error -> failwithf "match did not finish: %A" error

            for event in outcome.Events do
                count <- count + 1

                // MatchEvent.id hashes every field bit-exactly; `%A` rounded floats to 10 digits and cost
                // more than the match itself.
                let (EventId id) = MatchEvent.id event
                hash <- (hash ^^^ uint64 (int event.Tick)) * 1099511628211UL
                hash <- (hash ^^^ id) * 1099511628211UL

            let world = outcome.Final

            seed, hash, count, world.State.HomeScore, world.State.AwayScore

        let results = seeds |> Array.Parallel.map digest
        let mutable combined = 14695981039346656037UL

        for seed, hash, count, home, away in results do
            printfn "  seed %-6d %016x  %6d events  %d-%d" seed hash count home away
            combined <- (combined ^^^ hash) * 1099511628211UL

        printfn "combined %016x" combined

    let private usage () =
        printfn "usage (any command takes --set Path.Field=value, repeatable; --heldout uses seeds 1..n):"

        printfn
            "  validate [n=8] [--weather]           banded metrics with 95%% intervals and causal funnels; --weather draws each match's pitch and air"

        printfn "  sweep <Path.Field> <v1,v2,...> [n=8]  one metric row per value"

        printfn
            "  physics                              scripted ball and body scenarios against provisional reference ranges"

        printfn
            "  physics-stats [n=8]                  acceleration, top speed and pass speed distributions from live matches"

        printfn
            "  aerial-stats [n=16]                  who wins aerial duels by height, jumping, heading and strength gap"

        printfn "  hash [n=4]                           event hash per seed; optimisations must keep it"
        printfn "  trace <seed>                         one match bit for bit, to find where two machines part"
        printfn "  profile [--gate budget.txt]          time and allocation per system; --gate fails over budget"
        printfn "  diagnose [n=4]"

        printfn "  setpieces [n=40] [--seed-base B]      set-piece timing, outcomes and bands over corpus matches"

        printfn "  laws [n=24] [--seed-base B]            positions when each restart is struck, against its law"

        printfn
            "  penalties [n=4000] [--seed-base B]     penalties taken alone: scored, saved, off, woodwork, guess split"

        printfn
            "  fit-beliefs [n=16] [rounds=6]        fit the carrier's possession, shot and pass beliefs to the engine's outcomes"

        printfn
            "  beliefs [n=24] [--seed-base B]        believed against realised possession, shot and pass beliefs; shot outcomes and pass failures"

        printfn
            "  what-if [n=24] [--seed-base B]        attacking moments played on many times: shooting at once against going on"

        printfn
            "  what-if-pass [n=12] [--seed-base B]   the best pass at each attacking moment against the best thing to do without passing"

        printfn "  fork-check [copies=12] [--seed-base B]  a copied match must end as its original did"

        printfn
            "  attack [n=8] [--seed-base B]          carrier decisions by distance: shot option, value against the best other, choice"

        printfn "  quick-styles [n=40] [--seed-base B]   fit what style and tiredness are worth in a background match"

        printfn "  quick-styles-check [n=24] [--seed-base B]  engine against background goal difference per pairing"

        printfn
            "  style A [n=16] [--seed-base B]        one philosophy against each other: a fifth of the table, to tune with"

        printfn
            "  reshape A [n=8]                       the same with one dial, the marking or the formation changed at a time"

        printfn
            "  styles [n=10] [--own-formation] [--seed-base B]  each philosophy against each other, both legs per fixture"

        printfn "  orders [n=6] [--seed-base B]          a side given each order or set-piece routine against itself"

        printfn
            "  knobs [n=6] [--only TEXT] [--seed-base B]           a neutral side against itself with one knob or formation changed"

        printfn
            "  formation-share [--seed-base B]       share of a career's sides fielding their philosophy's formation"

        printfn "  style-shots A B [n=12] [--seed-base B]  shots and goals by distance for two philosophies, both legs"

        printfn
            "  box-receptions A B [n=12]             how marked a receiver is when a pass reaches him within 11 m of goal"

        printfn
            "  breaks A B [n=12]                     what A does with a ball won in its own half in the next ten seconds"

        printfn "  block A B [n=12] [--with-ball]        where A's men stand, against where they are told to"
        printfn "  own-goals [n=24]                      the scorer's last touch before each own goal"
        printfn "  offsides [n=8]                        the receiver's distance past the offside line as passes leave"
        printfn "  crosses [n=8]                         each open-play cross by its first touch and what followed"
        printfn "  shot-outcomes [n=8]                   each shot by its first touch and what followed"
        printfn "  headers [n=8]                         headed shots and goals by the strike that delivered the ball"
        printfn "  turnovers [n=8]                       each change of control by its cause and where the ball was won"
        printfn "  fatigue A B [n=6]                     high-speed running and full-time condition per outfielder"

        printfn
            "  ablate A B [n=12]                     A against B with one of A's instructions at a time set to B's value"

        printfn
            "  carry-duels A B [n=12]                the nearest defender's intent and distance while A carries within 30 m of goal"

        printfn
            "  close-shots A B [n=12]                where a shooter within 11 m got the ball and how far he carried it"

        printfn
            "  keepers [n=40] [--seed-base B]        shots on target by what decided them (keeper diagnosis), by distance and height"

        printfn
            "  people [seasons=10] [seeds=3]         a manager who answers every decision: what he is asked, how often, what is remembered, save size"

        printfn
            "  national [seasons=4] [seed]  a career in charge of a national team: matches, messages, quiet stretches and the board"

        printfn
            "  careers [seasons=10] [seeds=1] [first seed]  three managers of different manner in the same world: abilities, traits, goals and who offers them a job"

        printfn
            "  free-agents [seasons=3] [seeds=1] [first seed]  how good the free players are, how long the good ones wait, and what a manager earns who signs them only to sell them"

        printfn
            "  market [seasons=10] [seeds=1] [first seed] [--countries ARG,BRA]  where the clubs' interest in a player stops, what money comes in and stays, and whether the market lives"

        printfn
            "  world-validate [seasons=5] [seed=0x5EED] [--countries ARG,BRA]  run headless seasons and judge the world's ecology"

        printfn
            "  world-bench <seasons> <ARG,BRA,...> [seed=0x5EED] [--days N] [--cups]  time the world loop per season (or N days), print a digest (and cup progress)"

        printfn
            "  world [seasons=3] [seed=0x5EED] [--with-user | --user-club NAME] [--keep-user] [--countries ARG,BRA]  run the shipped world through the daily loop, print metrics"

        1

    [<EntryPoint>]
    let main argv =
        match Overrides.parse (List.ofArray argv) with
        | Error e ->
            eprintfn "%s" e
            2
        | Ok(cfg, applied, args) ->
            let heldOut = List.contains "--heldout" args
            let ownThread = List.contains "--own-thread" args
            SimulatorRunner.weather <- List.contains "--weather" args

            let args =
                args
                |> List.filter (fun arg -> arg <> "--heldout" && arg <> "--own-thread" && arg <> "--weather")

            let label =
                if applied.IsEmpty then
                    "default config"
                else
                    String.concat " " applied

            let label = if heldOut then $"{label}, held-out seeds" else label

            let label =
                if SimulatorRunner.weather then
                    $"{label}, drawn weather"
                else
                    label

            match args with
            | [ "trace"; seed ] ->
                traceCmd ownThread cfg (uint64 seed)
                0
            | "hash" :: rest ->
                hashCmd ownThread cfg (seedsFor heldOut (defaultArgs rest [ "4" ] |> List.head |> int))
                0
            | [ "physics" ] ->
                PhysicsLab.run' cfg
                0
            | "aerial-stats" :: rest ->
                AerialReport.run cfg (seedsFor heldOut (defaultArgs rest [ "16" ] |> List.head |> int))
                0
            | "physics-stats" :: rest ->
                PhysicsLab.stats cfg (seedsFor heldOut (defaultArgs rest [ "8" ] |> List.head |> int))
                0
            | "validate" :: rest ->
                let n = defaultArgs rest [ "8" ] |> List.head |> int
                Report.print label (Report.run cfg (seedsFor heldOut n))
                0
            | [ "sweep"; path; values ] ->
                sweepCmd cfg path (values.Split(',') |> List.ofArray) (seedsFor heldOut 8)
                0
            | [ "sweep"; path; values; n ] ->
                sweepCmd cfg path (values.Split(',') |> List.ofArray) (seedsFor heldOut (int n))
                0
            | [ "profile" ] -> profileCmd ownThread 0 cfg 42UL None
            | [ "profile"; "--warm"; n ] -> profileCmd ownThread (int n) cfg 42UL None
            | [ "profile"; "--gate"; path ] -> profileCmd ownThread 2 cfg 42UL (Some path)
            | "bench" :: rest -> benchCmd ownThread cfg 42UL (countArg rest 8)
            | "quick-fit" :: rest ->
                let perPair = defaultArgs rest [ "6" ] |> List.head |> int
                printfn "%A" (QuickFit.fit cfg perPair)
                0
            | "quick-styles" :: rest ->
                QuickFit.fitStyles cfg (countArg rest 40) (seedBaseArg rest)
                0
            | "quick-styles-check" :: rest ->
                QuickFit.validateStyles cfg (countArg rest 24) (seedBaseArg rest)
                0
            | "contrast-groups" :: d :: rest ->
                QuickFit.contrastGroups cfg (float32 d) (defaultArgs rest [ "12" ] |> List.head |> int)
                0
            | "contrast" :: d :: rest ->
                QuickFit.contrast cfg (float32 d) (defaultArgs rest [ "12" ] |> List.head |> int)
                0
            | "side-flow" :: rest ->
                QuickFit.sideFlow cfg (defaultArgs rest [ "12" ] |> List.head |> int)
                0
            | "contrast-attributes" :: d :: n :: names ->
                QuickFit.contrastAttributes cfg (float32 d) (int n) names
                0
            | [ "turnovers"; d; n; name ] ->
                QuickFit.turnovers cfg (float32 d) (int n) name
                0
            | "contrast-flow" :: d :: rest ->
                QuickFit.contrastFlow cfg (float32 d) (defaultArgs rest [ "36" ] |> List.head |> int)
                0
            | "technical-flow" :: d :: rest ->
                QuickFit.technicalFlow cfg (float32 d) (defaultArgs rest [ "36" ] |> List.head |> int)
                0
            | "technical-counts" :: d :: rest ->
                QuickFit.technicalCounts cfg (float32 d) (defaultArgs rest [ "36" ] |> List.head |> int)
                0
            | "losses" :: rest ->
                QuickFit.losses cfg (defaultArgs rest [ "12" ] |> List.head |> int)
                0
            | "side-counts" :: rest ->
                QuickFit.sideCounts cfg (defaultArgs rest [ "12" ] |> List.head |> int)
                0
            | "quick-goals" :: rest ->
                QuickFit.traceGoals cfg (defaultArgs rest [ "3" ] |> List.head |> int)
                0
            | "quick-validate" :: rest ->
                let perPair = defaultArgs rest [ "4" ] |> List.head |> int
                QuickFit.validate cfg perPair
                0
            | "shifts" :: rest ->
                shiftsCmd (defaultArgs rest [ "16" ] |> List.head |> int) cfg
                0
            | "diagnose" :: rest ->
                let n = defaultArgs rest [ "4" ] |> List.head |> int
                diagnoseCmd n cfg
                0
            | "setpieces" :: rest ->
                SetPieceReport.run cfg (countArg rest 40) (seedBaseArg rest)
                0
            | "penalties" :: rest ->
                SetPieceReport.penalties cfg (countArg rest 4000) (seedBaseArg rest)
                0
            | "shootouts" :: rest ->
                SetPieceReport.shootouts cfg (countArg rest 40) (seedBaseArg rest)
                0
            | "laws" :: rest ->
                SetPieceReport.laws cfg (countArg rest 24) (seedBaseArg rest)
                0
            | "aerials" :: rest ->
                SetPieceReport.aerials cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "keepers" :: rest ->
                KeeperReport.run cfg (countArg rest 40) (seedBaseArg rest)
                0
            | "fit-beliefs" :: rest ->
                let numbers =
                    rest
                    |> List.choose (fun a ->
                        match Int32.TryParse a with
                        | true, v -> Some v
                        | _ -> None)

                let n = numbers |> List.tryItem 0 |> Option.defaultValue 16
                let rounds = numbers |> List.tryItem 1 |> Option.defaultValue 6
                BeliefFit.run cfg n rounds (seedBaseArg rest)
                0
            | "beliefs" :: rest ->
                BeliefFit.report cfg (countArg rest 24) (seedBaseArg rest)
                0
            | "attack" :: rest ->
                AttackReport.run cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "formation-share" :: rest ->
                StyleMatrix.formationShare cfg (seedBaseArg rest)
                0
            | "knobs" :: rest ->
                let only =
                    match List.tryFindIndex ((=) "--only") rest with
                    | Some index -> List.item (index + 1) rest
                    | None -> ""

                StyleMatrix.knobs cfg only (countArg rest 6) (seedBaseArg rest)
                0
            | "orders" :: rest ->
                OrderReport.run cfg (countArg rest 6) (seedBaseArg rest)
                0
            | "own-goals" :: rest ->
                StyleMatrix.ownGoals cfg (countArg rest 24) (seedBaseArg rest)
                0
            | "offsides" :: rest ->
                StyleMatrix.offsides cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "crosses" :: rest ->
                StyleMatrix.crosses false cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "turnovers" :: rest ->
                StyleMatrix.turnovers cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "headers" :: rest ->
                StyleMatrix.headers cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "shot-outcomes" :: rest ->
                StyleMatrix.crosses true cfg (countArg rest 8) (seedBaseArg rest)
                0
            | "fatigue" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.fatigue cfg (countArg rest 6) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "breaks" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.breaks cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "block" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.block (List.contains "--with-ball" rest) cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "ablate" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.ablate cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "carry-duels" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.carryDuels cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "close-shots" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.closeShots cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "box-receptions" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.boxReceptions cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn "unknown philosophy"
                    1
            | "style-shots" :: a :: b :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a, FootballEngine.Domain.Philosophy.tryParse b with
                | Some a, Some b ->
                    StyleMatrix.shots cfg (countArg rest 12) (seedBaseArg rest) a b
                    0
                | _ ->
                    eprintfn
                        "unknown philosophy: use %s"
                        (FootballEngine.Domain.Philosophy.all
                         |> List.map FootballEngine.Domain.Philosophy.code
                         |> String.concat ", ")

                    1
            | "style" :: a :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a with
                | Some a ->
                    StyleMatrix.row cfg (countArg rest 16) (seedBaseArg rest) a
                    0
                | None ->
                    eprintfn "unknown philosophy"
                    2
            | "reshape" :: a :: rest ->
                match FootballEngine.Domain.Philosophy.tryParse a with
                | Some a ->
                    StyleMatrix.reshape cfg (countArg rest 8) (seedBaseArg rest) a
                    0
                | None ->
                    eprintfn "unknown philosophy"
                    2
            | "styles" :: rest ->
                StyleMatrix.run (List.contains "--own-formation" rest) cfg (countArg rest 10) (seedBaseArg rest)
                0
            | "collective-audit" :: rest ->
                let mirror = List.contains "--mirror" rest

                let skill =
                    match List.tryFindIndex ((=) "--skill") rest with
                    | Some i when i + 1 < rest.Length -> float32 (float rest[i + 1])
                    | _ -> 70.0f

                let positional =
                    rest
                    |> List.indexed
                    |> List.filter (fun (i, arg) ->
                        arg <> "--mirror"
                        && arg <> "--skill"
                        && arg <> "--seed-base"
                        && not (i > 0 && (rest[i - 1] = "--skill" || rest[i - 1] = "--seed-base")))
                    |> List.map snd

                let n = countArg positional 4
                CollectiveAudit.run mirror skill cfg (seedBaseArg rest) n |> ignore
                0
            | "philosophy-audit" :: rest ->
                CollectiveAudit.philosophyAudit cfg (seedBaseArg rest) (countArg rest 2)
                0
            | "fork-check" :: rest ->
                match MatchFork.verify cfg (seedBaseArg rest) (countArg rest 12) with
                | [] ->
                    printfn "every copy finished as its original did"
                    0
                | ticks ->
                    printfn "copies taken at these ticks ended differently: %A" ticks
                    1
            | "what-if" :: rest ->
                WhatIf.run cfg (seedBaseArg rest) (countArg rest 24) 4
                0
            | "what-if-pass" :: rest ->
                WhatIf.passes cfg (seedBaseArg rest) (countArg rest 12) 4
                0
            | "stat-audit" :: rest ->
                AttributeAudit.run cfg (seedBaseArg rest) (countArg rest 2)
                0
            | "play-film" :: rest ->
                let mirror = List.contains "--mirror" rest

                let skill =
                    match List.tryFindIndex ((=) "--skill") rest with
                    | Some i when i + 1 < rest.Length -> float32 (float rest[i + 1])
                    | _ -> 70.0f

                let outDir =
                    match List.tryFindIndex ((=) "--out") rest with
                    | Some i when i + 1 < rest.Length -> rest[i + 1]
                    | _ -> "artifacts/lab/clips/latest"

                let seed =
                    rest
                    |> List.indexed
                    |> List.tryPick (fun (i, arg) ->
                        if
                            arg = "--mirror"
                            || arg = "--skill"
                            || arg = "--out"
                            || (i > 0 && (rest[i - 1] = "--skill" || rest[i - 1] = "--out"))
                        then
                            None
                        else
                            match UInt64.TryParse arg with
                            | true, v -> Some v
                            | _ -> None)
                    |> Option.defaultValue 42UL

                PlayFilm.run seed mirror skill outDir cfg
            | "play-scenarios" :: rest ->
                let outDir =
                    match List.tryFindIndex ((=) "--out") rest with
                    | Some i when i + 1 < rest.Length -> rest[i + 1]
                    | _ -> "artifacts/lab/clips/scenarios"

                PlayFilm.runScenarios outDir cfg
            | "train-collective" :: rest ->
                let refit = List.contains "--refit-beliefs" rest

                let numbers =
                    rest
                    |> List.indexed
                    |> List.filter (fun (i, arg) ->
                        arg <> "--refit-beliefs"
                        && arg <> "--seed-base"
                        && not (i > 0 && rest[i - 1] = "--seed-base"))
                    |> List.choose (fun (_, arg) ->
                        match Int32.TryParse arg with
                        | true, v -> Some v
                        | _ -> None)

                let gens = numbers |> List.tryItem 0 |> Option.defaultValue 8
                let pop = numbers |> List.tryItem 1 |> Option.defaultValue 10
                let matches = numbers |> List.tryItem 2 |> Option.defaultValue 4
                LabTrainer.run LabTrainer.Collective cfg gens pop matches (seedBaseArg rest) refit
            | "train-stats" :: rest ->
                let refit = List.contains "--refit-beliefs" rest

                let numbers =
                    rest
                    |> List.indexed
                    |> List.filter (fun (i, arg) ->
                        arg <> "--refit-beliefs"
                        && arg <> "--seed-base"
                        && not (i > 0 && rest[i - 1] = "--seed-base"))
                    |> List.choose (fun (_, arg) ->
                        match Int32.TryParse arg with
                        | true, v -> Some v
                        | _ -> None)

                let gens = numbers |> List.tryItem 0 |> Option.defaultValue 6
                let pop = numbers |> List.tryItem 1 |> Option.defaultValue 8
                let matches = numbers |> List.tryItem 2 |> Option.defaultValue 4
                LabTrainer.run LabTrainer.Stats cfg gens pop matches (seedBaseArg rest) refit
            | "world-validate" :: rest ->
                let countries =
                    match rest |> List.tryFindIndex ((=) "--countries") with
                    | Some index when index + 1 < rest.Length -> rest[index + 1].Split ',' |> List.ofArray
                    | _ -> []

                let positional =
                    rest
                    |> List.indexed
                    |> List.filter (fun (index, arg) ->
                        arg <> "--countries" && not (index > 0 && rest[index - 1] = "--countries"))
                    |> List.map snd

                let seasons =
                    positional |> List.tryItem 0 |> Option.map int |> Option.defaultValue 5

                let seed =
                    positional
                    |> List.tryItem 1
                    |> Option.map uint64
                    |> Option.defaultValue 0x5EEDUL

                WorldValidate.run seasons seed countries
            | "world-bench" :: seasons :: countries :: rest ->
                let days =
                    rest
                    |> List.tryFindIndex ((=) "--days")
                    |> Option.bind (fun index -> rest |> List.tryItem (index + 1))
                    |> Option.map int

                // The value after --days is consumed with it, so it is not read as the seed.
                let seed =
                    rest
                    |> List.indexed
                    |> List.tryPick (fun (index, arg) ->
                        if arg.StartsWith "--" || (index > 0 && rest[index - 1] = "--days") then
                            None
                        else
                            Some(uint64 arg))
                    |> Option.defaultValue 0x5EEDUL

                WorldBench.run
                    (int seasons)
                    days
                    (List.contains "--cups" rest)
                    seed
                    (countries.Split(',', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray)
            | "people" :: rest ->
                let number index fallback =
                    rest |> List.tryItem index |> Option.map int |> Option.defaultValue fallback

                PeopleSoak.run (number 0 10) (number 1 3)
            | "national" :: rest ->
                NationalSoak.run
                    (rest |> List.tryHead |> Option.map int |> Option.defaultValue 4)
                    (rest |> List.tryItem 1 |> Option.map uint64 |> Option.defaultValue 0x5EEDUL)
            | "careers" :: rest ->
                let number index fallback =
                    rest |> List.tryItem index |> Option.map int |> Option.defaultValue fallback

                // A third number starts the seeds elsewhere, to judge on careers the tuning never saw.
                CareerSoak.run (number 0 10) (number 1 1) (uint64 (number 2 0x5EED))
            | "free-agents" :: rest ->
                let number index fallback =
                    rest |> List.tryItem index |> Option.map uint64 |> Option.defaultValue fallback

                FreeAgentSoak.run (int (number 0 3UL)) (int (number 1 1UL)) (number 2 0x5EEDUL)
            | "market" :: rest ->
                let countries, numbers =
                    match rest |> List.tryFindIndex ((=) "--countries") with
                    | Some index when index + 1 < rest.Length ->
                        rest[index + 1].Split ',' |> List.ofArray, List.removeManyAt index 2 rest
                    | _ -> [ "ARG" ], rest

                let number index fallback =
                    numbers
                    |> List.tryItem index
                    |> Option.map uint64
                    |> Option.defaultValue fallback

                MarketSoak.run (int (number 0 10UL)) (int (number 1 1UL)) (number 2 0x5EEDUL) countries
            | "world" :: rest ->
                let withUser = List.contains "--with-user" rest

                let userClub =
                    rest
                    |> List.tryFindIndex ((=) "--user-club")
                    |> Option.bind (fun index -> List.tryItem (index + 1) rest)

                // The first country is the primary one (the user's league); the rest are generated alongside it.
                let countryList =
                    match rest |> List.tryFindIndex ((=) "--countries") with
                    | Some index -> rest |> List.tryItem (index + 1)
                    | None ->
                        rest
                        |> List.tryPick (fun arg ->
                            if arg.StartsWith "--countries=" then
                                Some(arg.Substring 12)
                            else
                                None)

                let countries =
                    countryList
                    |> Option.map (fun list -> list.Split(',', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray)
                    |> Option.defaultValue [ "ARG" ]

                let keepUser = List.contains "--keep-user" rest

                // The value after a bare --countries flag is consumed with it, so it is not read as a season count.
                let rest =
                    rest
                    |> List.indexed
                    |> List.filter (fun (index, arg) ->
                        arg <> "--with-user"
                        && arg <> "--keep-user"
                        && arg <> "--user-club"
                        && not (index > 0 && rest[index - 1] = "--user-club")
                        && not (arg.StartsWith "--countries")
                        && not (index > 0 && rest[index - 1] = "--countries"))
                    |> List.map snd

                let seasons = rest |> List.tryItem 0 |> Option.map int |> Option.defaultValue 3

                let seed =
                    rest |> List.tryItem 1 |> Option.map uint64 |> Option.defaultValue 0x5EEDUL

                WorldSoak.run seasons seed withUser userClub countries keepUser
            | command :: _ ->
                // The whole list buried the mistake; the names alone fit on a screen.
                eprintfn "unknown command or missing argument: %s. Run without arguments for the list." command
                1
            | [] -> usage ()
