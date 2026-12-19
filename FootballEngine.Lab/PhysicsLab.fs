namespace FootballEngine.Lab

open System
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// Scripted scenarios through the real integrators with no decisions, and distributions measured from live matches.
/// The numbers printed here are the baseline every physics stage compares against.
module PhysicsLab =

    let private dt = 1.0 / 40.0

    let private hypot (a: float) (b: float) = sqrt (a * a + b * b)

    type BallTrace =
        { Time: float[]
          X: float[]
          Y: float[]
          Z: float[]
          Speed: float[]
          Vz: float[] }

    let private fly (cfg: BalanceConfig) x0 z0 speed elevation wz wy seconds =
        let ball = cfg.Ball
        let steps = int (seconds / dt)

        let mutable m: BallDynamics.Motion =
            { X = x0
              Y = 0.0
              Z = z0
              Vx = speed * cos elevation
              Vy = 0.0
              Vz = speed * sin elevation
              Wx = 0.0
              Wy = wy
              Wz = wz }

        let t = Array.zeroCreate (steps + 1)
        let xs = Array.zeroCreate (steps + 1)
        let ys = Array.zeroCreate (steps + 1)
        let zs = Array.zeroCreate (steps + 1)
        let sp = Array.zeroCreate (steps + 1)
        let vz = Array.zeroCreate (steps + 1)

        let record i =
            t[i] <- float i * dt
            xs[i] <- m.X
            ys[i] <- m.Y
            zs[i] <- m.Z
            sp[i] <- sqrt (m.Vx * m.Vx + m.Vy * m.Vy + m.Vz * m.Vz)
            vz[i] <- m.Vz

        record 0

        for i in 1..steps do
            BallDynamics.advance ball dt 0<subtick> &m |> ignore
            record i

        { Time = t
          X = xs
          Y = ys
          Z = zs
          Speed = sp
          Vz = vz }

    let private at (trace: BallTrace) (time: float) =
        min (trace.Time.Length - 1) (int (time / dt))

    let private crossing (trace: BallTrace) distance =
        let i = trace.X |> Array.findIndex (fun x -> x >= distance)
        trace.Time[i], trace.Speed[i]

    type GroundPass =
        { SpeedAt10: float
          SpeedAt20: float
          SpeedAt30: float
          TimeTo30: float }

    let groundPass cfg =
        let trace = fly cfg 0.0 0.0 18.0 0.0 0.0 (18.0 / float cfg.Ball.Radius) 5.0
        let _, s10 = crossing trace 10.0
        let _, s20 = crossing trace 20.0
        let t30, s30 = crossing trace 30.0

        { SpeedAt10 = s10
          SpeedAt20 = s20
          SpeedAt30 = s30
          TimeTo30 = t30 }

    type Bounces =
        { Count: int
          Landing: float
          Heights: float list
          Speeds: float list }

    let private bounces (trace: BallTrace) =
        let found = ResizeArray<int>()

        for i in 1 .. trace.Vz.Length - 1 do
            if trace.Vz[i - 1] < -0.5 && trace.Vz[i] > 0.0 then
                found.Add i

        let ends = Seq.append (Seq.skip 1 found) [ trace.Z.Length ] |> Seq.toArray

        let heights =
            [ for k in 0 .. found.Count - 1 -> Array.max trace.Z[found[k] .. ends[k] - 1] ]

        let speeds = [ for k in 0 .. found.Count - 1 -> trace.Speed[found[k]] ]

        { Count = found.Count
          Landing = if found.Count = 0 then nan else trace.X[found[0]]
          Heights = heights
          Speeds = speeds }

    type Cross =
        { Apex: float
          Carry: float
          Curl: float }

    let cross cfg =
        let trace = fly cfg 0.0 0.3 24.0 0.3 25.0 0.0 4.0
        let b = bounces trace
        let first = trace.X |> Array.findIndex (fun x -> x >= b.Landing)

        { Apex = Array.max trace.Z
          Carry = b.Landing
          Curl = trace.Y[first] }

    type Chip =
        { ChipApex: float
          ChipLanding: float
          ChipBounces: int }

    let chip cfg =
        let trace = fly cfg 0.0 0.0 15.0 0.75 0.0 -40.0 6.0
        let b = bounces trace

        { ChipApex = Array.max trace.Z
          ChipLanding = b.Landing
          ChipBounces = b.Count }

    let longBall cfg =
        let trace = fly cfg 0.0 0.3 26.0 0.6 0.0 0.0 12.0
        bounces trace

    type Body =
        { Time: float[]
          X: float[]
          Y: float[]
          Vx: float[]
          Vy: float[] }

    let private systemContext () =
        { Ctx = TestBuilders.formationCtx ()
          Clock = SimulationClock.defaultClock }

    let private quiet = { EventFlags.Bits = 0UL }

    let private driver () =
        let world = TestBuilders.formationWorld ()

        world.State <-
            { world.State with
                Flow = MatchFlow.Live }

        let slot = 5

        for side in MatchWorld.sides do
            let frame = (MatchWorld.team world side).Frame

            for other in MatchWorld.activeSlots frame do
                if side <> ClubSide.Home || other <> slot then
                    frame.PosX[other] <- float32 (-50 + other)
                    frame.PosY[other] <- if side = ClubSide.Home then 40.0f else -40.0f
                    frame.VelX[other] <- 0.0f
                    frame.VelY[other] <- 0.0f
                    frame.TargetVelX[other] <- 0.0f
                    frame.TargetVelY[other] <- 0.0f

        let frame = world.Home.Frame
        frame.PosX[slot] <- -52.0f
        frame.PosY[slot] <- 0.0f
        frame.BodyFacing[slot] <- 0.0f
        frame.TargetFacing[slot] <- 0.0f

        world.State <-
            { world.State with
                Ball =
                    { world.State.Ball with
                        Position =
                            { world.State.Ball.Position with
                                X = 0.0<meter>
                                Y = -45.0<meter> } } }

        world, slot

    let private run (world: World) slot (phases: (float * float32 * float32) list) =
        let sys = systemContext ()
        let frame = world.Home.Frame
        let perSecond = sys.Clock.SubTicksPerSecond
        let dtBody = 1.0 / float perSecond
        let t = ResizeArray()
        let xs = ResizeArray()
        let ys = ResizeArray()
        let vxs = ResizeArray()
        let vys = ResizeArray()

        let record i =
            t.Add(float i * dtBody)
            xs.Add(float frame.PosX[slot])
            ys.Add(float frame.PosY[slot])
            vxs.Add(float frame.VelX[slot])
            vys.Add(float frame.VelY[slot])

        let mutable i = 0
        record 0

        for seconds, tx, ty in phases do
            frame.TargetVelX[slot] <- tx
            frame.TargetVelY[slot] <- ty

            if tx <> 0.0f || ty <> 0.0f then
                frame.TargetFacing[slot] <- float32 (atan2 (float ty) (float tx))

            for _ in 1 .. int (seconds * float perSecond) do
                ContactDynamics.step
                    sys
                    (Rng.ofSeed 1UL)
                    world
                    { Events = ResizeArray()
                      Flags = quiet
                      Applied = ResizeArray() }
                |> ignore

                world.State <-
                    { world.State with
                        Tick = world.State.Tick + 1<subtick> }

                i <- i + 1
                record i

        { Time = t.ToArray()
          X = xs.ToArray()
          Y = ys.ToArray()
          Vx = vxs.ToArray()
          Vy = vys.ToArray() }

    let private speedAt (b: Body) i =
        sqrt (b.Vx[i] * b.Vx[i] + b.Vy[i] * b.Vy[i])

    let private timeToDistance (b: Body) distance =
        let i = b.X |> Array.findIndex (fun x -> x - b.X[0] >= distance)
        b.Time[i]


    type Sprint =
        {
            T5: float
            T10: float
            T20: float
            T30: float
            /// Timed as a sprint test times it: the runner starts 0.5 m behind the first gate, so he is already moving
            /// when the clock starts. The references are gate times; timing from a true standstill adds about 0.3 s.
            Gate10: float
            Gate30: float
            PeakAcceleration: float
            TopSpeed: float
        }

    let sprint (cfg: BalanceConfig) =
        let runTarget = float32 cfg.Movement.SprintSpeed
        let world, slot = driver ()
        let b = run world slot [ 8.0, runTarget, 0.0f ]
        let n = b.Time.Length
        let speed = Array.init n (speedAt b)

        let peak =
            seq { 1 .. n - 1 }
            |> Seq.map (fun i -> (speed[i] - speed[i - 1]) / dt)
            |> Seq.max

        { T5 = timeToDistance b 5.0
          T10 = timeToDistance b 10.0
          T20 = timeToDistance b 20.0
          T30 = timeToDistance b 30.0
          Gate10 = timeToDistance b 10.5 - timeToDistance b 0.5
          Gate30 = timeToDistance b 30.5 - timeToDistance b 0.5
          PeakAcceleration = peak * 1.0
          TopSpeed = Array.max speed }

    type Cut =
        { Degrees: int
          TurnTime: float
          Radius: float
          SpeedLoss: float
          Entry: float }

    let cut (cfg: BalanceConfig) degrees =
        let runTarget = float32 cfg.Movement.SprintSpeed
        let world, slot = driver ()
        let rad = float degrees * Math.PI / 180.0
        let tx = runTarget * float32 (cos rad)
        let ty = runTarget * float32 (sin rad)
        let b = run world slot [ 7.0, runTarget, 0.0f; 6.0, tx, ty ]
        let sys = systemContext ()
        let start = int (7.0 * float sys.Clock.SubTicksPerSecond)
        let entry = speedAt b start

        let reached i =
            let heading = atan2 b.Vy[i] b.Vx[i]
            let error = abs (atan2 (sin (heading - rad)) (cos (heading - rad)))
            error < 10.0 * Math.PI / 180.0 && speedAt b i > 0.5

        let finish =
            seq { start .. b.Time.Length - 1 }
            |> Seq.tryFind reached
            |> Option.defaultValue (b.Time.Length - 1)

        let path =
            seq { start + 1 .. finish }
            |> Seq.sumBy (fun i -> hypot (b.X[i] - b.X[i - 1]) (b.Y[i] - b.Y[i - 1]))

        let minSpeed = seq { start..finish } |> Seq.map (speedAt b) |> Seq.min

        { Degrees = degrees
          TurnTime = b.Time[finish] - b.Time[start]
          Radius = path / rad
          SpeedLoss = entry - minSpeed
          Entry = entry }

    type Stop =
        { Distance: float
          StopTime: float
          PeakDeceleration: float }

    let stop (cfg: BalanceConfig) =
        let runTarget = float32 cfg.Movement.SprintSpeed
        let world, slot = driver ()
        let b = run world slot [ 7.0, runTarget, 0.0f; 3.0, 0.0f, 0.0f ]
        let start = int (7.0 * float SimulationClock.defaultClock.SubTicksPerSecond)
        let n = b.Time.Length

        let finish =
            seq { start .. n - 1 }
            |> Seq.tryFind (fun i -> speedAt b i < 0.2)
            |> Option.defaultValue (n - 1)

        let peak =
            seq { start + 1 .. finish }
            |> Seq.map (fun i -> (speedAt b (i - 1) - speedAt b i) / dt)
            |> Seq.max

        { Distance = b.X[finish] - b.X[start]
          StopTime = b.Time[finish] - b.Time[start]
          PeakDeceleration = peak }

    let private inEnvironment (env: MatchEnvironment) (cfg: BalanceConfig) =
        { cfg with
            Ball = MatchEnvironment.ballConfig env cfg.Ball }

    let private turfs =
        [ "neutral", MatchEnvironment.neutral
          "dry-short-firm",
          { MatchEnvironment.neutral with
              GrassLength = 0.02<meter>
              Moisture = 0.0
              Firmness = 0.8 }
          "wet-long-soft",
          { MatchEnvironment.neutral with
              GrassLength = 0.035<meter>
              Moisture = 0.9
              Firmness = 0.3 } ]

    let private airs =
        [ "no-wind", MatchEnvironment.neutral
          "tail-wind-6",
          { MatchEnvironment.neutral with
              WindX = 6.0<meterPerSecond> }
          "head-wind-6",
          { MatchEnvironment.neutral with
              WindX = -6.0<meterPerSecond> }
          "altitude-2200m",
          { MatchEnvironment.neutral with
              Altitude = 2200.0<meter> } ]

    let private environmentScenarios (cfg: BalanceConfig) =
        let f (xs: float list) =
            xs |> List.map (sprintf "%.2f") |> String.concat "/"

        printfn ""
        printfn "turf and air: the same scenarios on other pitches and days"

        for name, env in turfs do
            let cfg = inEnvironment env cfg
            let g = groundPass cfg
            let lb = longBall cfg

            printfn
                "ground-pass 18 m/s on %s: speed@10/20/30 %.2f/%.2f/%.2f m/s  t30 %.2f s"
                name
                g.SpeedAt10
                g.SpeedAt20
                g.SpeedAt30
                g.TimeTo30

            printfn
                "long-ball 26 m/s el 0.60 on %s: bounces %d  landing %.1f m  heights %s m  speeds %s m/s"
                name
                lb.Count
                lb.Landing
                (f (List.truncate 3 lb.Heights))
                (f (List.truncate 3 lb.Speeds))

        for name, env in airs do
            let trace = fly (inEnvironment env cfg) 0.0 0.3 25.0 0.5 0.0 0.0 6.0
            let b = bounces trace

            printfn
                "lofted 25 m/s el 0.50 in %s: apex %.2f m  landing %.1f m  sideways %.2f m"
                name
                (Array.max trace.Z)
                b.Landing
                (trace.Y[trace.X |> Array.findIndex (fun x -> x >= b.Landing)])

    /// A strike with the foot through the ball's centre, or off it by `offset` metres across the line, by a player of the
    /// given Strength and technique: what leaves and how it turns.
    let private swingScenarios (cfg: BalanceConfig) =
        let rest: Swing.Incoming =
            { BallVelocity = Swing.zero
              BallSpin = Swing.zero }

        let radius = float cfg.Ball.Radius

        for level in [ 40.0; 70.0; 90.0 ] do
            let fastest = Swing.maxSpeed cfg.Swing Swing.Surface.Instep level level false

            let out =
                Swing.contact
                    cfg.Swing
                    cfg.Ball
                    Swing.Surface.Instep
                    (Swing.vector fastest 0.0 0.0)
                    (Swing.vector -radius 0.0 0.0)
                    rest

            printfn
                "max-instep-shot Strength %.0f technique %.0f: foot %.1f m/s  ball %.1f m/s"
                level
                level
                fastest
                (Swing.length out.Velocity)

        let wanted = Swing.vector 25.0 0.0 0.0

        let solved =
            Swing.solve cfg.Swing cfg.Ball Swing.Surface.Instep rest wanted Swing.zero

        for millimetres in [ 5.0; 15.0 ] do
            let moved =
                Swing.vector solved.Contact.X (solved.Contact.Y + millimetres / 1000.0) solved.Contact.Z

            let scaled = float cfg.Ball.Radius / Swing.length moved

            let out =
                Swing.contact
                    cfg.Swing
                    cfg.Ball
                    Swing.Surface.Instep
                    solved.Foot
                    (Swing.vector (moved.X * scaled) (moved.Y * scaled) (moved.Z * scaled))
                    rest

            printfn
                "off-centre-instep %.0f mm of a 25 m/s drive: direction %.2f deg  speed %.2f m/s  spin about vertical %.1f rad/s"
                millimetres
                (atan2 out.Velocity.Y out.Velocity.X * 180.0 / Math.PI)
                (Swing.length out.Velocity)
                out.Spin.Z

        for surface, name in
            [ Swing.Surface.Inside, "inside"
              Swing.Surface.Instep, "instep"
              Swing.Surface.Head, "head" ] do
            let aim = 0.03
            let gain = Swing.directionGain cfg.Swing cfg.Ball surface
            let drive = Swing.solve cfg.Swing cfg.Ball surface rest wanted Swing.zero
            let mutable rng = Rng.ofSeed 5UL
            let angles = Array.zeroCreate<float> 2000

            for i in 0 .. angles.Length - 1 do
                let struct (strike, next) =
                    Swing.execute cfg.Ball drive (radius * aim / gain) 0.0 0.0 100.0 rng

                rng <- next
                let out = Swing.contact cfg.Swing cfg.Ball surface strike.Foot strike.Contact rest
                angles[i] <- atan2 out.Velocity.Y out.Velocity.X

            let mean = Array.average angles
            let spread = sqrt (angles |> Array.averageBy (fun a -> (a - mean) ** 2.0))
            printfn "aim-spread %s: asked sigma %.4f rad  measured %.4f rad over 2000 strikes" name aim spread

    let run' (cfg: BalanceConfig) =
        let g = groundPass cfg
        let c = cross cfg
        let ch = chip cfg
        let lb = longBall cfg
        let s = sprint cfg
        let c90 = cut cfg 90
        let c180 = cut cfg 180
        let st = stop cfg

        let f (xs: float list) =
            xs |> List.map (sprintf "%.2f") |> String.concat "/"

        printfn
            "== physics lab (body target speed = Movement.SprintSpeed): scripted scenarios, real integrators, no decisions =="

        printfn
            "ground-pass 18 m/s rolling: speed@10/20/30 %.2f/%.2f/%.2f m/s  t30 %.2f s"
            g.SpeedAt10
            g.SpeedAt20
            g.SpeedAt30
            g.TimeTo30

        printfn "driven-cross 24 m/s el 0.30 sidespin 25: apex %.2f m  carry %.1f m  curl %.2f m" c.Apex c.Carry c.Curl

        printfn
            "chip 15 m/s el 0.75 backspin 40: apex %.2f m  landing %.1f m  bounces %d"
            ch.ChipApex
            ch.ChipLanding
            ch.ChipBounces

        printfn
            "long-ball 26 m/s el 0.60: bounces %d  heights %s m  speeds %s m/s"
            lb.Count
            (f (List.truncate 3 lb.Heights))
            (f (List.truncate 3 lb.Speeds))

        printfn
            "sprint-from-rest: t5/10/20/30 %.2f/%.2f/%.2f/%.2f s  peak-accel %.2f m/s2  top %.2f m/s"
            s.T5
            s.T10
            s.T20
            s.T30
            s.PeakAcceleration
            s.TopSpeed

        for c in [ c90; c180 ] do
            printfn
                "cut-%d at %.2f m/s: turn-time %.2f s  radius %.2f m  speed-loss %.2f m/s"
                c.Degrees
                c.Entry
                c.TurnTime
                c.Radius
                c.SpeedLoss

        printfn
            "hard-stop from sprint: distance %.2f m  time %.2f s  peak-decel %.2f m/s2"
            st.Distance
            st.StopTime
            st.PeakDeceleration

        environmentScenarios cfg
        swingScenarios cfg

        printfn ""
        printfn "against provisional reference ranges (to be replaced by open tracking data):"

        for range, value in
            [ PhysicsReference.sprint10, s.Gate10
              PhysicsReference.sprint30, s.Gate30
              PhysicsReference.topSpeed, s.TopSpeed
              PhysicsReference.peakAcceleration, s.PeakAcceleration
              PhysicsReference.peakDeceleration, st.PeakDeceleration
              PhysicsReference.groundPass30Time, g.TimeTo30 ] do
            printfn "%s" (PhysicsReference.line range value)

    // ---- distributions from live matches ----

    type private Samples =
        { Accel: ResizeArray<float>
          Decel: ResizeArray<float>
          TopSpeeds: ResizeArray<float>
          Passes: ResizeArray<struct (float * float)>
          Shots: ResizeArray<float>
          Receptions: ResizeArray<float> }

    let private sampleEvery = 4

    let private measureMatch (cfg: BalanceConfig) (seed: uint64) =
        let samples =
            { Accel = ResizeArray()
              Decel = ResizeArray()
              TopSpeeds = ResizeArray()
              Passes = ResizeArray()
              Shots = ResizeArray()
              Receptions = ResizeArray() }

        let perSecond = float SimulationClock.defaultClock.SubTicksPerSecond
        let span = float sampleEvery / perSecond
        let previous = Array.zeroCreate<float> 64
        let top = Array.zeroCreate<float> 64
        let mutable ticks = 0
        let mutable prevBall = 0.0
        let mutable active = false
        let mutable launch = 0.0
        let mutable ox = 0.0
        let mutable oy = 0.0

        SimulatorRunner.runObserved cfg seed (fun world _ ->
            ticks <- ticks + 1
            let ball = world.State.Ball.Position
            let bs = sqrt (float (ball.Vx * ball.Vx + ball.Vy * ball.Vy + ball.Vz * ball.Vz))
            let bx, by = float ball.X, float ball.Y

            if world.State.Flow = MatchFlow.Live then
                if bs - prevBall > 3.0 then
                    active <- bs >= 6.0
                    launch <- bs

                    if world.State.Ball.LastStrike = Some StrikeKind.Shot then
                        samples.Shots.Add bs

                    ox <- bx
                    oy <- by
                elif active then
                    if prevBall > 4.0 && prevBall - bs > 0.35 * prevBall && float ball.Z < 0.5 then
                        let distance = hypot (bx - ox) (by - oy)

                        if distance >= 3.0 then
                            samples.Passes.Add(struct (distance, launch))
                            samples.Receptions.Add prevBall

                        active <- false
                    elif bs < 1.0 then
                        active <- false
            else
                active <- false

            prevBall <- bs

            for side in MatchWorld.sides do
                let frame = (MatchWorld.team world side).Frame
                let offset = if side = ClubSide.Home then 0 else 32

                for slot in MatchWorld.activeSlots frame do
                    let key = offset + slot
                    let speed = hypot (float frame.VelX[slot]) (float frame.VelY[slot])

                    if speed > top[key] then
                        top[key] <- speed

                    if ticks % sampleEvery = 0 && world.State.Flow = MatchFlow.Live then
                        let delta = (speed - previous[key]) / span

                        if previous[key] > 0.0 || speed > 0.0 then
                            if delta > 0.0 then
                                samples.Accel.Add delta
                            else
                                samples.Decel.Add -delta

                        previous[key] <- speed
                    elif ticks % sampleEvery = 0 then
                        previous[key] <- speed)
        |> ignore

        for v in top do
            if v > 0.0 then
                samples.TopSpeeds.Add v

        samples

    let private percentile (values: ResizeArray<float>) p =
        if values.Count = 0 then
            nan
        else
            let sorted = values.ToArray() |> Array.sort
            sorted[min (sorted.Length - 1) (int (p * float sorted.Length))]

    let stats (cfg: BalanceConfig) (seeds: uint64[]) =
        let all = seeds |> Array.Parallel.map (measureMatch cfg)

        let merge (pick: Samples -> ResizeArray<'T>) =
            let result = ResizeArray<'T>()

            for s in all do
                result.AddRange(pick s)

            result

        let accel = merge _.Accel
        let decel = merge _.Decel
        let top = merge _.TopSpeeds
        let passes = merge _.Passes
        let receptions = merge _.Receptions
        let shots = merge _.Shots
        printfn "== physics stats (%d matches, sampled every %d ticks in live play) ==" seeds.Length sampleEvery

        let row name (values: ResizeArray<float>) unit =
            printfn
                "  %-24s n=%-7d p10 %6.2f  p50 %6.2f  p90 %6.2f  p99 %6.2f %s"
                name
                values.Count
                (percentile values 0.10)
                (percentile values 0.50)
                (percentile values 0.90)
                (percentile values 0.99)
                unit

        row "acceleration" accel "m/s2"
        row "deceleration" decel "m/s2"
        row "top speed per player" top "m/s"
        row "ball speed at reception" receptions "m/s"
        row "shot speed" shots "m/s"
        printfn "  pass speed by distance (any kick launched >= 6 m/s that ran >= 3 m to a reception):"

        let buckets =
            [ "0-10 m", 0.0, 10.0
              "10-20 m", 10.0, 20.0
              "20-35 m", 20.0, 35.0
              "35+ m", 35.0, infinity ]

        let medians = ResizeArray()

        for name, lo, hi in buckets do
            let v = ResizeArray<float>()

            for struct (d, s) in passes do
                if d >= lo && d < hi then
                    v.Add s

            row ("pass " + name) v "m/s"
            medians.Add(percentile v 0.50)

        printfn ""
        printfn "against provisional reference ranges (to be replaced by open tracking data):"
        printfn "%s" (PhysicsReference.line PhysicsReference.topSpeed (percentile top 0.90))
        printfn "%s" (PhysicsReference.line PhysicsReference.peakAcceleration (percentile accel 0.99))
        printfn "%s" (PhysicsReference.line PhysicsReference.peakDeceleration (percentile decel 0.99))
        printfn "%s" (PhysicsReference.line PhysicsReference.shotSpeed (percentile shots 0.50))

        for range, value in List.zip PhysicsReference.passSpeedByDistance (List.ofSeq medians) do
            printfn "%s" (PhysicsReference.line range value)
