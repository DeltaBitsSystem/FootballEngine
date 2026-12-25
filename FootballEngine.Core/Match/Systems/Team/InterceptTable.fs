namespace FootballEngine.Core.Match

/// RoboCup InterceptTable, adapted. Who reaches the ball first decides
/// whether the side attacks or defends, so every player is reduced to one
/// number: how many ticks until they can control the ball (stepped rolling-ball
/// model sharing BallAero's drag), plus the team aggregates (self/teammate/
/// opponent/ball step) HELIOS uses for pressing, situation, passing and
/// positioning. Pure and deterministic.
module InterceptTable =

    [<Struct>]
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

    let parameters (intercept: InterceptConfig) (movement: MovementConfig) (ball: BallConfig) : InterceptParams =
        // This closed-form race estimate is conservative; authoritative motion remains BallDynamics.
        { Ball = ball
          PlayerSpeedPerSecond = movement.SprintSpeed
          PlayerAcceleration = bodyAcceleration movement
          ControlRadius = intercept.ControlRadius
          MaxSteps = intercept.MaxSteps
          RollTableResolution = intercept.RollTableResolution
          RollTableMaxSpeed = intercept.RollTableMaxSpeed }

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

    /// Tables each thread keeps at hand. A match uses three: the team's race, the pass's longer one and the boot of the
    /// man chasing a loose ball. With one place fewer they evicted each other on every race.
    [<Literal>]
    let private RecentTables = 4

    [<Sealed; AllowNullLiteral>]
    type private RecentRoll
        (
            ball: BallConfig,
            steps: int,
            resolution: float<meterPerSecond>,
            maxSpeed: float<meterPerSecond>,
            table: RollTable
        ) =
        member _.Ball = ball
        member _.Steps = steps
        member _.Resolution = resolution
        member _.MaxSpeed = maxSpeed
        member _.Table = table

    [<AbstractClass; Sealed>]
    type RollTables =
        static let tables =
            System.Collections.Concurrent.ConcurrentDictionary<RollKey, RollTable>()

        // The tables this thread used last, found without hashing: a match asks for one twice per race.
        [<System.ThreadStatic; DefaultValue>]
        static val mutable private recent: RecentRoll[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private next: int

        static member For(p: InterceptParams) : RollTable =
            if isNull RollTables.recent then
                RollTables.recent <- Array.zeroCreate RecentTables

            let recent = RollTables.recent
            let mutable table = null
            let mutable i = 0

            while isNull table && i < recent.Length do
                let candidate = recent[i]

                if
                    not (isNull candidate)
                    && obj.ReferenceEquals(candidate.Ball, p.Ball)
                    && candidate.Steps = p.MaxSteps
                    && candidate.Resolution = p.RollTableResolution
                    && candidate.MaxSpeed = p.RollTableMaxSpeed
                then
                    table <- candidate.Table

                i <- i + 1

            if not (isNull table) then
                table
            else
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

                // A table is up to ~3.6 MB and a sweep over ball parameters makes one per variant; dropping them all past
                // a bound keeps memory flat, and threads still holding an evicted table keep using it safely.
                if tables.Count >= 32 then
                    tables.Clear()

                let table = tables.GetOrAdd(key, fun _ -> RollTable p)

                recent[RollTables.next] <-
                    RecentRoll(p.Ball, p.MaxSteps, p.RollTableResolution, p.RollTableMaxSpeed, table)

                RollTables.next <- (RollTables.next + 1) % recent.Length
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

    [<Sealed; AllowNullLiteral>]
    type private RecentReach
        (
            speed: float<meterPerSecond>,
            acceleration: float<meterPerSecondSquared>,
            control: float<meter>,
            steps: int,
            table: float[]
        ) =
        member _.Speed = speed
        member _.Acceleration = acceleration
        member _.Control = control
        member _.Steps = steps
        member _.Table = table

    /// A player's reach after n steps depends only on the race parameters, not on the ball, so every rolled ball
    /// of the same parameters shares one table. Tables are immutable and keyed by their parameters: `sweep` runs
    /// matches with different configs in parallel, and a single mutable slot would make them evict each other.
    [<AbstractClass; Sealed>]
    type private ReachTables =
        static let tables = System.Collections.Concurrent.ConcurrentDictionary<ReachKey, float[]>()

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private recent: RecentReach[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private next: int

        static member For(p: InterceptParams) : float[] =
            if isNull ReachTables.recent then
                ReachTables.recent <- Array.zeroCreate RecentTables

            let recent = ReachTables.recent
            let mutable table = null
            let mutable i = 0

            while isNull table && i < recent.Length do
                let candidate = recent[i]

                if
                    not (isNull candidate)
                    && candidate.Speed = p.PlayerSpeedPerSecond
                    && candidate.Acceleration = p.PlayerAcceleration
                    && candidate.Control = p.ControlRadius
                    && candidate.Steps = p.MaxSteps
                then
                    table <- candidate.Table

                i <- i + 1

            if not (isNull table) then
                table
            else
                let key =
                    { Speed = p.PlayerSpeedPerSecond
                      Acceleration = p.PlayerAcceleration
                      Control = p.ControlRadius
                      Steps = p.MaxSteps }

                let table =
                    tables.GetOrAdd(
                        key,
                        fun _ ->
                            let control = float p.ControlRadius
                            Array.init (p.MaxSteps + 1) (fun n -> control + reachableDistance p (float n * float dt))
                    )

                recent[ReachTables.next] <-
                    RecentReach(p.PlayerSpeedPerSecond, p.PlayerAcceleration, p.ControlRadius, p.MaxSteps, table)

                ReachTables.next <- (ReachTables.next + 1) % recent.Length
                table

    /// Slack on the distance a race may skip: the rolled positions drift from the ideal straight line by rounding, far
    /// below this over any horizon.
    [<Literal>]
    let private SkipSlack = 1e-6

    [<Sealed; AllowNullLiteral>]
    type RolledBall(initial: InterceptParams, ball: Spatial) =
        let mutable p = initial
        let mutable reaches = ReachTables.For p
        let mutable table = RollTables.For p
        let mutable startX = 0.0
        let mutable startY = 0.0
        // The roll is a straight segment from the start: both velocity components shrink by the same factor each step.
        let mutable dirX = 0.0
        let mutable dirY = 0.0
        let mutable launch = 0.0
        // The table cell serving this launch speed, or -1 when the roll is stepped exactly.
        let mutable cell = -1
        // Distances of a ball rolled step by step, filled up to the furthest step asked for, and its speed there.
        let mutable stepped = Array.zeroCreate<float> (p.MaxSteps + 1)
        let mutable filled = 0
        let mutable speed = 0.0
        // The most the gap between a body and the ball can shrink in one step: the ball never rolls faster than it was
        // struck and nobody runs faster than his top speed.
        let mutable closing = 0.0
        let mutable bodyX: float[] = Array.empty
        let mutable bodyY: float[] = Array.empty

        let aim x y directionX directionY launchSpeed =
            startX <- x
            startY <- y
            dirX <- directionX
            dirY <- directionY
            launch <- launchSpeed
            cell <- table.Cell launch
            filled <- 0
            speed <- launch
            closing <- max 1e-9 ((launch + float p.PlayerSpeedPerSecond) * float dt)

        let aimAt (ball: Spatial) =
            let vx = float ball.Vx
            let vy = float ball.Vy
            let launchSpeed = sqrt (vx * vx + vy * vy)

            if launchSpeed > 0.0 then
                aim (float ball.X) (float ball.Y) (vx / launchSpeed) (vy / launchSpeed) launchSpeed
            else
                aim (float ball.X) (float ball.Y) 0.0 0.0 launchSpeed

        do aimAt ball

        let rolledTo n =
            if cell >= 0 then
                table.At(cell, launch, n)
            else
                while filled < n do
                    speed <- stepSpeed p speed
                    stepped[filled + 1] <- stepped[filled] + speed * float dt
                    filled <- filled + 1

                stepped[n]

        /// The first step up to `limit` at which the body reaches the ball, or -1. A step is looked at only when the gap
        /// left at the last one could have closed by then, so the answer is the one a scan of every step gives and a
        /// race over a hundred steps looks at a handful.
        let firstStep (playerX: float) (playerY: float) (limit: int) =
            // Most bodies are too far from the whole roll to reach it by the limit; a comparison of squares says so.
            let inRange =
                limit >= 0
                && (let px = playerX - startX
                    let py = playerY - startY
                    let along = px * dirX + py * dirY
                    let length = launch * float dt * float limit

                    let t =
                        if along < 0.0 then 0.0
                        elif along > length then length
                        else along

                    let dx = px - dirX * t
                    let dy = py - dirY * t
                    let cutoff = reaches[limit] + SkipSlack
                    dx * dx + dy * dy <= cutoff * cutoff)

            let mutable n = if inRange then 0 else limit + 1
            let mutable found = -1

            while found < 0 && n <= limit do
                let rolled = rolledTo n
                let dx = playerX - (startX + dirX * rolled)
                let dy = playerY - (startY + dirY * rolled)
                let reach = reaches[n]
                let distanceSq = dx * dx + dy * dy

                if distanceSq <= reach * reach then
                    found <- n
                else
                    let skip = (sqrt distanceSq - reach - SkipSlack) / closing
                    n <- n + max 1 (int (min skip (float p.MaxSteps)))

            found

        let using (parameters: InterceptParams) =
            if parameters.MaxSteps + 1 > stepped.Length then
                stepped <- Array.zeroCreate (parameters.MaxSteps + 1)

            p <- parameters
            reaches <- ReachTables.For parameters
            table <- RollTables.For parameters

        /// Re-aims the roll at a new ball, keeping the buffers: passes and intercepts are raced thousands of times
        /// a match, and two fresh arrays per race were a sixth of a match's allocations.
        member _.Reset(parameters: InterceptParams, next: Spatial) =
            using parameters
            aimAt next

        /// The race parameters alone, for a caller that then aims many balls under them.
        member _.Use(parameters: InterceptParams) = using parameters

        /// The roll from a point along a unit direction at a launch speed, under the parameters in use.
        member _.Aim(x: float, y: float, directionX: float, directionY: float, launchSpeed: float) =
            aim x y directionX directionY launchSpeed

        /// Scratch coordinates for `FirstArrival` callers, owned by the roll so a race gathers its bodies without
        /// allocating.
        member _.Bodies(capacity: int) : struct (float[] * float[]) =
            if bodyX.Length < capacity then
                bodyX <- Array.zeroCreate capacity
                bodyY <- Array.zeroCreate capacity

            struct (bodyX, bodyY)

        /// The first step up to `limit` at which a body at this point has the ball in reach, or -1.
        member _.FirstStep(playerX: float, playerY: float, limit: int) : int =
            firstStep playerX playerY (min limit p.MaxSteps)

        /// Whether the player reaches the ball within `limit` steps: the same test as `StepsFor(px, py) <= limit`,
        /// without rolling the ball past a step that can no longer change the verdict.
        member _.ReachesWithin(px: float<meter>, py: float<meter>, limit: int) : bool =
            limit >= p.MaxSteps || firstStep (float px) (float py) limit >= 0

        member _.StepsFor(px: float<meter>, py: float<meter>) : int =
            let step = firstStep (float px) (float py) p.MaxSteps
            if step < 0 then p.MaxSteps else step

        /// Where the ball has rolled to after n steps.
        member _.PointAt(n: int) : struct (float * float) =
            let rolled = rolledTo n
            struct (startX + dirX * rolled, startY + dirY * rolled)

        /// min(limit, the smallest `StepsFor` over the first `count` bodies): each body is raced only up to the step
        /// before the best arrival so far.
        member _.FirstArrival(px: float[], py: float[], count: int, limit: int) : int =
            if count <= 0 then
                limit
            else
                let mutable best = min limit p.MaxSteps

                for i in 0 .. count - 1 do
                    let step = firstStep px[i] py[i] (best - 1)

                    if step >= 0 then
                        best <- step

                best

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
        let rolled = RolledBalls.Rent(p, ball)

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
        RolledBalls.Return rolled

        let ballStep = min selfStep (min teammateStep opponentStep)

        { ComputedAt = world.State.Tick
          SelfStep = selfStep
          TeammateStep = teammateStep
          OpponentStep = opponentStep
          BallStep = ballStep
          SlotSteps = ourSteps }

    let computeBothInto (p: InterceptParams) (world: World) : unit =
        let ball = world.State.Ball.Position
        let maxSteps = p.MaxSteps
        let rolled = RolledBalls.Rent(p, ball)

        let sideInfo side (steps: int[]) =
            let frame = (MatchWorld.team world side).Frame
            Array.fill steps 0 steps.Length maxSteps
            let mutable bestStep = maxSteps
            let mutable secondStep = maxSteps

            for slot in MatchWorld.activeSlots frame do
                let step = rolled.StepsFor(MatchWorld.posX frame slot, MatchWorld.posY frame slot)
                steps.[slot] <- step

                if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                    if step < bestStep then
                        secondStep <- bestStep
                        bestStep <- step
                    elif step < secondStep then
                        secondStep <- step

            struct (bestStep, secondStep)

        let homeSteps = world.Home.Intercept.SlotSteps
        let awaySteps = world.Away.Intercept.SlotSteps
        let struct (homeBest, homeSecond) = sideInfo ClubSide.Home homeSteps
        let struct (awayBest, awaySecond) = sideInfo ClubSide.Away awaySteps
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
