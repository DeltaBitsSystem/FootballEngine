namespace FootballEngine.Core.Match

/// RoboCup InterceptTable, adapted. Who reaches the ball first decides
/// whether the side attacks or defends, so every player is reduced to one
/// number: how many ticks until they can control the ball (stepped rolling-ball
/// model sharing BallAero's drag), plus the team aggregates (self/teammate/
/// opponent/ball step) HELIOS uses for pressing, situation, passing and
/// positioning. Pure and deterministic.
module InterceptTable =

    // Reference record because it holds the `BallConfig` reference: `[<Struct>]` triggered BulkMoveWithWriteBarrier on every pass.
    type InterceptParams =
        {
            Ball: BallConfig
            PlayerSpeedPerSecond: float<meterPerSecond>
            /// The body's acceleration limit: a race from a standstill is not run at top speed from the first step.
            PlayerAcceleration: float<meterPerSecondSquared>
            ControlRadius: float<meter> // kickable area
            MaxSteps: int // horizon cap: beyond this many ticks the ball is treated as unreachable
            /// Grid step of the tabulated roll in launch speed; see `RollTable`.
            RollTableResolution: float<meterPerSecond>
            /// Fastest launch speed the table covers; zero disables the table and rolls every ball step by step.
            RollTableMaxSpeed: float<meterPerSecond>
        }

    /// The race step, shared with the planner so both integrate the same roll.
    let dt = 1.0<second> / 40.0

    /// The push of an average runner's legs from rest, the one ContactDynamics integrates through Locomotion.
    let bodyAcceleration (movement: MovementConfig) =
        Locomotion.averagePropulsion movement * 1.0<meterPerSecondSquared>

    /// Distance covered from a standstill after the given time, on the runner's force-velocity curve.
    let reachableDistance (p: InterceptParams) (seconds: float) =
        let top = float p.PlayerSpeedPerSecond
        let acceleration = float p.PlayerAcceleration

        // Validation keeps real configs positive; a hand-built zero means the instant-top-speed idealisation.
        if acceleration <= 0.0 then
            top * seconds
        else
            Locomotion.distanceFromRest top (top / acceleration) seconds

    [<AbstractClass; Sealed>]
    type private ParamsCache =
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private hasDefault: bool

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defControl: float<meter>

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defMaxSteps: int

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defRollRes: float<meterPerSecond>

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defRollMax: float<meterPerSecond>

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defMovement: MovementConfig

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defBall: BallConfig

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private defParams: InterceptParams

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private hasCustom: bool

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custControl: float<meter>

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custMaxSteps: int

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custRollRes: float<meterPerSecond>

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custRollMax: float<meterPerSecond>

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custMovement: MovementConfig

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custBall: BallConfig

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private custParams: InterceptParams

        static member GetDefault
            (intercept: InterceptConfig, movement: MovementConfig, ball: BallConfig)
            : InterceptParams =
            if
                ParamsCache.hasDefault
                && obj.ReferenceEquals(ParamsCache.defMovement, movement)
                && obj.ReferenceEquals(ParamsCache.defBall, ball)
                && ParamsCache.defControl = intercept.ControlRadius
                && ParamsCache.defMaxSteps = intercept.MaxSteps
                && ParamsCache.defRollRes = intercept.RollTableResolution
                && ParamsCache.defRollMax = intercept.RollTableMaxSpeed
            then
                ParamsCache.defParams
            else
                let built =
                    { Ball = ball
                      PlayerSpeedPerSecond = movement.SprintSpeed
                      PlayerAcceleration = bodyAcceleration movement
                      ControlRadius = intercept.ControlRadius
                      MaxSteps = intercept.MaxSteps
                      RollTableResolution = intercept.RollTableResolution
                      RollTableMaxSpeed = intercept.RollTableMaxSpeed }

                ParamsCache.hasDefault <- true
                ParamsCache.defControl <- intercept.ControlRadius
                ParamsCache.defMaxSteps <- intercept.MaxSteps
                ParamsCache.defRollRes <- intercept.RollTableResolution
                ParamsCache.defRollMax <- intercept.RollTableMaxSpeed
                ParamsCache.defMovement <- movement
                ParamsCache.defBall <- ball
                ParamsCache.defParams <- built
                built

        static member GetCustom
            (intercept: InterceptConfig, movement: MovementConfig, ball: BallConfig, controlRadius: float<meter>)
            : InterceptParams =
            if
                ParamsCache.hasCustom
                && obj.ReferenceEquals(ParamsCache.custMovement, movement)
                && obj.ReferenceEquals(ParamsCache.custBall, ball)
                && ParamsCache.custControl = controlRadius
                && ParamsCache.custMaxSteps = intercept.MaxSteps
                && ParamsCache.custRollRes = intercept.RollTableResolution
                && ParamsCache.custRollMax = intercept.RollTableMaxSpeed
            then
                ParamsCache.custParams
            else
                let built =
                    { Ball = ball
                      PlayerSpeedPerSecond = movement.SprintSpeed
                      PlayerAcceleration = bodyAcceleration movement
                      ControlRadius = controlRadius
                      MaxSteps = intercept.MaxSteps
                      RollTableResolution = intercept.RollTableResolution
                      RollTableMaxSpeed = intercept.RollTableMaxSpeed }

                ParamsCache.hasCustom <- true
                ParamsCache.custControl <- controlRadius
                ParamsCache.custMaxSteps <- intercept.MaxSteps
                ParamsCache.custRollRes <- intercept.RollTableResolution
                ParamsCache.custRollMax <- intercept.RollTableMaxSpeed
                ParamsCache.custMovement <- movement
                ParamsCache.custBall <- ball
                ParamsCache.custParams <- built
                built

    let parameters (intercept: InterceptConfig) (movement: MovementConfig) (ball: BallConfig) : InterceptParams =
        // This closed-form race estimate is conservative; authoritative motion remains BallDynamics.
        ParamsCache.GetDefault(intercept, movement, ball)

    let parametersWithControl
        (intercept: InterceptConfig)
        (movement: MovementConfig)
        (ball: BallConfig)
        (controlRadius: float<meter>)
        : InterceptParams =
        ParamsCache.GetCustom(intercept, movement, ball, controlRadius)

    /// Ground speed after one prediction step: turf resistance plus air drag, as BallDynamics rolls the ball.
    let private nextGroundSpeed (p: InterceptParams) speed =
        let loss =
            (p.Ball.RollingResistance * float p.Ball.Gravity
             + BallAero.dragDeceleration p.Ball speed)
            * float dt

        max 0.0 (speed - loss)

    /// Predicted rolling-ball state after n ticks; the per-step loop is bounded by MaxSteps.
    let ballInertiaPoint (p: InterceptParams) (ball: Spatial) (n: int) : Spatial =
        let mutable x, y = float ball.X, float ball.Y
        let mutable vx, vy = float ball.Vx, float ball.Vy

        // Decelerate, then move: the same order BallDynamics uses when it rolls the ball.
        for _ in 1..n do
            let speed = sqrt (vx * vx + vy * vy)

            if speed > 1e-9 then
                let scale = nextGroundSpeed p speed / speed
                vx <- vx * scale
                vy <- vy * scale

            x <- x + vx * float dt
            y <- y + vy * float dt

        { X = x * 1.0<meter>
          Y = y * 1.0<meter>
          Z = 0.0<meter>
          Vx = vx * 1.0<meterPerSecond>
          Vy = vy * 1.0<meterPerSecond>
          Vz = 0.0<meterPerSecond> }

    /// Speed after one prediction step; a ball already at rest stays at rest.
    let stepSpeed (p: InterceptParams) (speed: float) =
        if speed > 1e-9 then nextGroundSpeed p speed else speed

    /// Cache identity of a roll table: every ball field `BallAero.dragDeceleration` and the turf resistance read,
    /// plus the table's own shape.
    [<Struct>]
    type private RollKey =
        { Gravity: float
          Rolling: float
          AirDensity: float
          Mass: float
          Radius: float
          DragSubcritical: float
          DragSupercritical: float
          CrisisSpeed: float
          CrisisWidth: float
          Steps: int
          Resolution: float
          MaxSpeed: float }

    /// Distance rolled after n steps as a function of launch speed, s(n; v0): the stepped 1D roll (decelerate, then
    /// move) tabulated on a uniform v0 grid so a straight roll costs one interpolation per step instead of a drag
    /// evaluation. Immutable once built, so matches on any thread share it.
    ///
    /// A node whose ball stops inside the horizon makes s(n; v0) kinked in v0 (the speed is clipped at zero), where
    /// linear interpolation is two orders of magnitude worse than in smooth cells; such cells are not served and
    /// the caller steps the roll exactly instead.
    [<Sealed; AllowNullLiteral>]
    type RollTable internal (p: InterceptParams) =
        let resolution = float p.RollTableResolution
        let steps = p.MaxSteps
        let width = steps + 1

        let nodes =
            if resolution > 0.0 && float p.RollTableMaxSpeed > 0.0 then
                int (float p.RollTableMaxSpeed / resolution) + 1
            else
                0

        let distance = Array.zeroCreate<float> (nodes * width)
        // First step at which the node's ball is at rest, or -1 when it still rolls at the horizon.
        let stop = Array.create nodes -1

        do
            for j in 0 .. nodes - 1 do
                let mutable v = float j * resolution
                let mutable s = 0.0
                let row = j * width

                if v <= 1e-9 then
                    stop[j] <- 0

                for n in 1..steps do
                    v <- stepSpeed p v
                    s <- s + v * float dt
                    distance[row + n] <- s

                    if v <= 1e-9 && stop[j] < 0 then
                        stop[j] <- n

        /// The cell holding this launch speed, or -1 when it must be rolled step by step: at rest, past the table, or
        /// in a cell where either node stops inside the horizon.
        member _.Cell(v0: float) : int =
            if nodes < 2 || not (v0 > 0.0) then
                -1
            else
                let j = int (v0 / resolution)

                if j + 1 >= nodes || stop[j] >= 0 || stop[j + 1] >= 0 then
                    -1
                else
                    j

        member _.At(cell: int, v0: float, n: int) : float =
            let f = (v0 - float cell * resolution) / resolution
            let lower = cell * width + n
            distance[lower] * (1.0 - f) + distance[lower + width] * f

    [<AbstractClass; Sealed>]
    type RollTables =
        static let tables =
            System.Collections.Concurrent.ConcurrentDictionary<RollKey, RollTable>()

        // The last table a thread used: a match keeps one ball config, so the dictionary is rarely consulted.
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private lastKey: RollKey

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private lastTable: RollTable

        static member For(p: InterceptParams) : RollTable =
            let b = p.Ball

            let key =
                { Gravity = float b.Gravity
                  Rolling = b.RollingResistance
                  AirDensity = b.AirDensity
                  Mass = b.Mass
                  Radius = float b.Radius
                  DragSubcritical = b.DragSubcritical
                  DragSupercritical = b.DragSupercritical
                  CrisisSpeed = float b.DragCrisisSpeed
                  CrisisWidth = float b.DragCrisisWidth
                  Steps = p.MaxSteps
                  Resolution = float p.RollTableResolution
                  MaxSpeed = float p.RollTableMaxSpeed }

            if not (isNull RollTables.lastTable) && RollTables.lastKey = key then
                RollTables.lastTable
            else
                // A table is ~1.8 MB and a sweep over ball parameters makes one per variant; dropping them all past
                // a bound keeps memory flat, and threads still holding an evicted table keep using it safely.
                if tables.Count >= 32 then
                    tables.Clear()

                let table = tables.GetOrAdd(key, fun _ -> RollTable p)
                RollTables.lastKey <- key
                RollTables.lastTable <- table
                table

    /// Smallest n in [0..MaxSteps] such that the player, running straight at
    /// the ball at PlayerSpeed, is within ControlRadius of the ball's inertia
    /// point at tick n. Equivalently: dist(player, ballAt(n)) - ControlRadius
    /// <= speed·dt·n. The reachable predicate is monotonic in n, so scanning
    /// upward and taking the first hit is exact; unreachable balls return
    /// MaxSteps, keeping the result deterministic. The roll is the exact stepped
    /// 1D roll along the launch direction, the reference the tabulated one is held to.
    let stepsToReach (p: InterceptParams) (ball: Spatial) (px: float<meter>) (py: float<meter>) : int =
        let control = float p.ControlRadius
        let stepSeconds = float dt
        let startX = float ball.X
        let startY = float ball.Y
        let launch = sqrt (float ball.Vx * float ball.Vx + float ball.Vy * float ball.Vy)
        let dirX = if launch > 0.0 then float ball.Vx / launch else 0.0
        let dirY = if launch > 0.0 then float ball.Vy / launch else 0.0
        let mutable speed = launch
        let mutable rolled = 0.0
        let playerX = float px
        let playerY = float py
        let mutable n = 0
        let mutable reached = false

        while not reached && n <= p.MaxSteps do
            let dx = playerX - (startX + dirX * rolled)
            let dy = playerY - (startY + dirY * rolled)
            let reach = control + reachableDistance p (float n * stepSeconds)

            if dx * dx + dy * dy <= reach * reach then
                reached <- true
            else
                speed <- stepSpeed p speed
                rolled <- rolled + speed * stepSeconds
                n <- n + 1

        if reached then n else p.MaxSteps

    /// The roll `stepsToReach` integrates, shared by every player raced against the same ball: the per-step drag
    /// dominated pass and pressing evaluation, and was being recomputed once per player. Steps are integrated
    /// lazily up to the furthest any query needs, with the same operations in the same order, so `StepsFor` equals
    /// `stepsToReach` for every player.
    [<Struct>]
    type private ReachKey =
        { Speed: float<meterPerSecond>
          Acceleration: float<meterPerSecondSquared>
          Control: float<meter>
          Steps: int }

    /// A player's reach after n steps depends only on the race parameters, not on the ball, so every rolled ball
    /// of the same parameters shares one table. Tables are immutable and keyed by their parameters: `sweep` runs
    /// matches with different configs in parallel, and a single mutable slot would make them evict each other.
    [<AbstractClass; Sealed>]
    type private ReachTables =
        static let tables =
            System.Collections.Concurrent.ConcurrentDictionary<ReachKey, struct (float[] * float[])>()

        // The last table a thread used: a match keeps one parameter set, so the dictionary is rarely consulted.
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private lastKey: ReachKey

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private lastReaches: float[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private lastReachesSq: float[]

        static member For(p: InterceptParams) : struct (float[] * float[]) =
            let key =
                { Speed = p.PlayerSpeedPerSecond
                  Acceleration = p.PlayerAcceleration
                  Control = p.ControlRadius
                  Steps = p.MaxSteps }

            if not (isNull ReachTables.lastReaches) && ReachTables.lastKey = key then
                struct (ReachTables.lastReaches, ReachTables.lastReachesSq)
            else
                let struct (reaches, reachesSq) =
                    tables.GetOrAdd(
                        key,
                        fun _ ->
                            let control = float p.ControlRadius

                            let r =
                                Array.init (p.MaxSteps + 1) (fun n ->
                                    control + reachableDistance p (float n * float dt))

                            let rSq = Array.init (p.MaxSteps + 1) (fun n -> r[n] * r[n])
                            struct (r, rSq)
                    )

                ReachTables.lastKey <- key
                ReachTables.lastReaches <- reaches
                ReachTables.lastReachesSq <- reachesSq
                struct (reaches, reachesSq)

    /// Slack on the exclusion distance: the rolled positions drift from the ideal straight line by rounding
    /// (below 1e-12 m over a 50-step roll), so a body this close to the limit is still scanned.
    [<Literal>]
    let private ExclusionSlack = 1e-6

    [<Sealed>]
    type RolledBall(initial: InterceptParams, ball: Spatial) =
        let mutable lastBall = initial.Ball
        let mutable lastMaxSteps = initial.MaxSteps
        let mutable lastRollRes = initial.RollTableResolution
        let mutable lastRollMax = initial.RollTableMaxSpeed
        let mutable lastSpeed = initial.PlayerSpeedPerSecond
        let mutable lastAccel = initial.PlayerAcceleration
        let mutable lastControl = initial.ControlRadius

        let mutable p = initial
        let mutable xs = Array.zeroCreate<float> (p.MaxSteps + 1)
        let mutable ys = Array.zeroCreate<float> (p.MaxSteps + 1)
        let struct (initReaches, initReachesSq) = ReachTables.For p
        let mutable reaches = initReaches
        let mutable reachesSq = initReachesSq
        let mutable filled = -1
        let mutable ballX = float ball.X
        let mutable ballY = float ball.Y
        let mutable velocityX = float ball.Vx
        let mutable velocityY = float ball.Vy
        let mutable table = RollTables.For p
        // The launch speed and, for a ball rolled step by step, its current speed and distance rolled.
        let mutable launch = 0.0
        let mutable speed = 0.0
        let mutable rolled = 0.0
        // The table cell serving this launch speed, or -1 when the roll is stepped exactly.
        let mutable cell = -1
        // The roll is a straight segment from the start: both velocity components are scaled by the same factor
        // each step and the speed never grows, so the path is no longer than speed * dt * MaxSteps.
        let mutable startX = 0.0
        let mutable startY = 0.0
        let mutable dirX = 0.0
        let mutable dirY = 0.0
        let mutable pathLength = 0.0
        // No scanned step can bring a body within this distance of the segment, or it is out of reach at every step.
        let mutable cutoffSq = 0.0
        let mutable bodyX: float[] = Array.empty
        let mutable bodyY: float[] = Array.empty
        let mutable alive: int[] = Array.empty

        let aim () =
            startX <- ballX
            startY <- ballY
            launch <- sqrt (velocityX * velocityX + velocityY * velocityY)

            if launch > 0.0 then
                dirX <- velocityX / launch
                dirY <- velocityY / launch
            else
                dirX <- 0.0
                dirY <- 0.0

            speed <- launch
            rolled <- 0.0
            cell <- table.Cell launch
            pathLength <- launch * float dt * float p.MaxSteps
            let cutoff = reaches[p.MaxSteps] + ExclusionSlack
            cutoffSq <- cutoff * cutoff

        do aim ()

        /// Whether the body is too far from the whole roll to reach it at any scanned step.
        let outOfRange (playerX: float) (playerY: float) =
            let along = (playerX - startX) * dirX + (playerY - startY) * dirY

            let t =
                if along < 0.0 then 0.0
                elif along > pathLength then pathLength
                else along

            let dx = playerX - (startX + dirX * t)
            let dy = playerY - (startY + dirY * t)
            dx * dx + dy * dy > cutoffSq

        let fillTo n =
            while filled < n do
                filled <- filled + 1

                if filled > 0 then
                    if cell >= 0 then
                        rolled <- table.At(cell, launch, filled)
                    else
                        speed <- stepSpeed p speed
                        rolled <- rolled + speed * float dt

                xs[filled] <- startX + dirX * rolled
                ys[filled] <- startY + dirY * rolled

        /// Re-aims the roll at a new ball, keeping the buffers: passes and intercepts are raced thousands of times
        /// a match, and two fresh arrays per race were a sixth of a match's allocations.
        member _.Reset(parameters: InterceptParams, next: Spatial) =
            if parameters.MaxSteps + 1 > xs.Length then
                xs <- Array.zeroCreate (parameters.MaxSteps + 1)
                ys <- Array.zeroCreate (parameters.MaxSteps + 1)

            p <- parameters

            if
                parameters.PlayerSpeedPerSecond <> lastSpeed
                || parameters.PlayerAcceleration <> lastAccel
                || parameters.ControlRadius <> lastControl
                || parameters.MaxSteps <> lastMaxSteps
            then
                let struct (nextReaches, nextReachesSq) = ReachTables.For parameters
                reaches <- nextReaches
                reachesSq <- nextReachesSq
                lastSpeed <- parameters.PlayerSpeedPerSecond
                lastAccel <- parameters.PlayerAcceleration
                lastControl <- parameters.ControlRadius

            if
                not (obj.ReferenceEquals(parameters.Ball, lastBall))
                || parameters.MaxSteps <> lastMaxSteps
                || parameters.RollTableResolution <> lastRollRes
                || parameters.RollTableMaxSpeed <> lastRollMax
            then
                table <- RollTables.For parameters
                lastBall <- parameters.Ball
                lastRollRes <- parameters.RollTableResolution
                lastRollMax <- parameters.RollTableMaxSpeed

            lastMaxSteps <- parameters.MaxSteps
            filled <- -1
            ballX <- float next.X
            ballY <- float next.Y
            velocityX <- float next.Vx
            velocityY <- float next.Vy
            aim ()

        /// Scratch coordinates for `FirstArrival` callers, owned by the roll so a race gathers its bodies without
        /// allocating.
        member _.Bodies(capacity: int) : struct (float[] * float[]) =
            if bodyX.Length < capacity then
                bodyX <- Array.zeroCreate capacity
                bodyY <- Array.zeroCreate capacity
                alive <- Array.zeroCreate capacity

            struct (bodyX, bodyY)

        /// Whether the player reaches the ball within `limit` steps: the same test as `StepsFor(px, py) <= limit`,
        /// without rolling the ball past a step that can no longer change the verdict.
        member _.ReachesWithin(px: float<meter>, py: float<meter>, limit: int) : bool =
            let playerX = float px
            let playerY = float py

            if outOfRange playerX playerY then
                limit >= p.MaxSteps
            else
                let last = min limit p.MaxSteps
                let mutable found = -1
                let mutable start = 0

                if filled >= 0 then
                    let preEnd = min filled last
                    found <- SimdKernels.firstStepWithinReach64 0 preEnd xs ys reachesSq playerX playerY
                    start <- preEnd + 1

                while found < 0 && start <= last do
                    let batchEnd = min last (start + 3)
                    fillTo batchEnd
                    found <- SimdKernels.firstStepWithinReach64 start batchEnd xs ys reachesSq playerX playerY
                    start <- batchEnd + 1

                found >= 0 || limit >= p.MaxSteps

        member _.StepsFor(px: float<meter>, py: float<meter>) : int =
            let playerX = float px
            let playerY = float py

            if outOfRange playerX playerY then
                p.MaxSteps
            else
                let last = p.MaxSteps
                let mutable found = -1
                let mutable start = 0

                if filled >= 0 then
                    let preEnd = min filled last
                    found <- SimdKernels.firstStepWithinReach64 0 preEnd xs ys reachesSq playerX playerY
                    start <- preEnd + 1

                while found < 0 && start <= last do
                    let batchEnd = min last (start + 3)
                    fillTo batchEnd
                    found <- SimdKernels.firstStepWithinReach64 start batchEnd xs ys reachesSq playerX playerY
                    start <- batchEnd + 1

                if found >= 0 then found else last

        /// min(limit, the smallest `StepsFor` over the first `count` bodies): every body that can still reach is
        /// checked at each step, so the scan stops at the first arrival instead of running each body to its end.
        member _.FirstArrival(px: float[], py: float[], count: int, limit: int) : int =
            if count <= 0 then
                limit
            else
                if alive.Length < count then
                    alive <- Array.zeroCreate count

                let horizon = min limit p.MaxSteps
                let mutable remaining = 0

                for i in 0 .. count - 1 do
                    if not (outOfRange px[i] py[i]) then
                        alive[remaining] <- i
                        remaining <- remaining + 1

                let mutable n = 0
                let mutable found = false

                while not found && remaining > 0 && n <= horizon do
                    if n > filled then
                        fillTo n

                    let rollX = xs[n]
                    let rollY = ys[n]
                    let reachSq = reachesSq[n]
                    let mutable k = 0

                    while not found && k < remaining do
                        let i = alive[k]
                        let dx = px[i] - rollX
                        let dy = py[i] - rollY

                        if dx * dx + dy * dy <= reachSq then
                            found <- true

                        k <- k + 1

                    if not found then
                        n <- n + 1

                if found then n else horizon

    /// Rolled balls lent per thread: matches run in parallel, and a race never outlives the call that rents it.
    [<AbstractClass; Sealed>]
    type RolledBalls =
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private free: System.Collections.Generic.Stack<RolledBall>

        static member Rent(p: InterceptParams, ball: Spatial) =
            if isNull RolledBalls.free then
                RolledBalls.free <- System.Collections.Generic.Stack()

            if RolledBalls.free.Count > 0 then
                let rolled = RolledBalls.free.Pop()
                rolled.Reset(p, ball)
                rolled
            else
                RolledBall(p, ball)

        static member Return(rolled: RolledBall) = RolledBalls.free.Push rolled

    /// Per-team aggregate: the minimum steps define who is first to the ball,
    /// which is what the pressing and situation logic compares. SelfStep and
    /// TeammateStep are the min over the side's active outfielders (GK
    /// excluded — a keeper's reach is not comparable to an outfielder's),
    /// OpponentStep the min over the opponent's, and BallStep = min(self,
    /// teammate, opponent). SlotSteps holds every active slot's own
    /// stepsToReach, the keeper's included so he can be sent to a loose ball in
    /// his area; sidelined or inactive slots get MaxSteps.
    let compute (p: InterceptParams) (world: World) (side: ClubSide) : InterceptState =
        let ball = world.State.Ball.Position
        let maxSteps = p.MaxSteps
        let rolled = RolledBall(p, ball)

        let sideInfo (side: ClubSide) : int[] * int * int * int =
            // Single pass: fill SlotSteps and track the team aggregate minima
            // (self, best slot, next-best) without allocating filter/map arrays.
            let frame = (MatchWorld.team world side).Frame
            let steps = Array.create frame.SlotCount maxSteps
            let mutable bestSlot = -1
            let mutable bestStep = maxSteps
            let mutable secondStep = maxSteps
            let mutable found = false

            for slot in MatchWorld.activeSlots frame do
                let s = rolled.StepsFor(MatchWorld.posX frame slot, MatchWorld.posY frame slot)
                steps.[slot] <- s

                if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                    found <- true

                    if s < bestStep then
                        secondStep <- bestStep
                        bestStep <- s
                        bestSlot <- slot
                    elif s < secondStep then
                        secondStep <- s

            steps, (if found then bestStep else maxSteps), bestSlot, (if found then secondStep else maxSteps)

        let ourSteps, selfStep, _, teammateStep = sideInfo side
        let _, opponentStep, _, _ = sideInfo (MatchWorld.oppOf side)

        let ballStep = min selfStep (min teammateStep opponentStep)

        { ComputedAt = world.State.Tick
          SelfStep = selfStep
          TeammateStep = teammateStep
          OpponentStep = opponentStep
          BallStep = ballStep
          SlotSteps = ourSteps }

    let private computeSideInto (rolled: RolledBall) (maxSteps: int) (frame: TeamFrame) (steps: int[]) =
        Array.fill steps 0 steps.Length maxSteps
        let mutable bestStep = maxSteps
        let mutable secondStep = maxSteps
        let active = MatchWorld.activeSlots frame
        let posX = frame.PosX
        let posY = frame.PosY
        let roles = frame.SlotRoles

        for i = 0 to active.Length - 1 do
            let slot = active.[i]

            let step =
                rolled.StepsFor(float posX.[slot] * 1.0<meter>, float posY.[slot] * 1.0<meter>)

            steps.[slot] <- step

            if roles.[slot] <> SlotRole.Goalkeeper then
                if step < bestStep then
                    secondStep <- bestStep
                    bestStep <- step
                elif step < secondStep then
                    secondStep <- step

        struct (bestStep, secondStep)

    let computeBothInto (p: InterceptParams) (world: World) : unit =
        let ball = world.State.Ball.Position
        let maxSteps = p.MaxSteps
        let rolled = RolledBalls.Rent(p, ball)
        let homeSteps = world.Home.Intercept.SlotSteps
        let awaySteps = world.Away.Intercept.SlotSteps

        let struct (homeBest, homeSecond) =
            computeSideInto rolled maxSteps world.Home.Frame homeSteps

        let struct (awayBest, awaySecond) =
            computeSideInto rolled maxSteps world.Away.Frame awaySteps

        RolledBalls.Return rolled

        world.Home.Intercept.ComputedAt <- world.State.Tick
        world.Home.Intercept.SelfStep <- homeBest
        world.Home.Intercept.TeammateStep <- homeSecond
        world.Home.Intercept.OpponentStep <- awayBest
        world.Home.Intercept.BallStep <- min homeBest (min homeSecond awayBest)

        world.Away.Intercept.ComputedAt <- world.State.Tick
        world.Away.Intercept.SelfStep <- awayBest
        world.Away.Intercept.TeammateStep <- awaySecond
        world.Away.Intercept.OpponentStep <- homeBest
        world.Away.Intercept.BallStep <- min awayBest (min awaySecond homeBest)
