namespace FootballEngine.Core.Match

/// The ground pass of every length, tabulated: a carrier weighs hundreds of them per decision and the exact roll solve
/// was the largest cost of choosing one. The strike itself solves its own exactly.
module PassTables =

    [<Sealed; AllowNullLiteral>]
    type PassTable
        internal
        (ball: BallConfig, arrival: float<meterPerSecond>, gain: float, resolution: float<meter>, longest: float) =
        let step = float resolution

        // The upper neighbour of the longest pass is read by the interpolation.
        let samples =
            Array.init (int (ceil (longest / step)) + 2) (fun i -> BallAero.pass ball arrival gain (float i * step))

        member _.At(distance: float) : BallAero.GroundPass =
            let position = max 0.0 distance / step
            let index = min (int position) (samples.Length - 2)
            let fraction = position - float index
            let low = samples[index]
            let high = samples[index + 1]

            { LaunchSpeed = low.LaunchSpeed + (high.LaunchSpeed - low.LaunchSpeed) * fraction
              Seconds = low.Seconds + (high.Seconds - low.Seconds) * fraction }

    [<Struct>]
    type private PassKey =
        { Ball: BallConfig
          Arrival: float<meterPerSecond>
          Gain: float
          Resolution: float<meter> }

    /// A table and the config that asked for it. Two matches with equal balls share one table built from the first's, so
    /// the ball remembered is the asker's: compared with the builder's, the second match never found its table again.
    [<Sealed; AllowNullLiteral>]
    type private RecentPasses(key: PassKey, table: PassTable) =
        member _.Table = table

        member _.Serves(ball: BallConfig, arrival: float<meterPerSecond>, gain: float, resolution: float<meter>) =
            obj.ReferenceEquals(key.Ball, ball)
            && key.Arrival = arrival
            && key.Gain = gain
            && key.Resolution = resolution

    /// Tables each thread keeps at hand: one per side, since tempo sets how fast a side's passes arrive, and a spare for
    /// each when a manager moves the dial.
    [<Literal>]
    let private RecentTables = 4

    [<AbstractClass; Sealed>]
    type private Tables =
        static let shared =
            System.Collections.Concurrent.ConcurrentDictionary<PassKey, PassTable>()

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private recent: RecentPasses[]

        [<System.ThreadStatic; DefaultValue>]
        static val mutable private next: int

        static member For(ball, arrival, gain, resolution) : PassTable =
            if isNull Tables.recent then
                Tables.recent <- Array.zeroCreate RecentTables

            let recent = Tables.recent
            let mutable table = null
            let mutable i = 0

            while isNull table && i < recent.Length do
                let candidate = recent[i]

                if not (isNull candidate) && candidate.Serves(ball, arrival, gain, resolution) then
                    table <- candidate.Table

                i <- i + 1

            if isNull table then
                // No pass is longer than the pitch's diagonal.
                let longest =
                    2.0 * sqrt (float Pitch.HalfLength ** 2.0 + float Pitch.HalfWidth ** 2.0)

                let key =
                    { Ball = ball
                      Arrival = arrival
                      Gain = gain
                      Resolution = resolution }

                table <- shared.GetOrAdd(key, fun _ -> PassTable(ball, arrival, gain, resolution, longest))
                recent[Tables.next] <- RecentPasses(key, table)
                Tables.next <- (Tables.next + 1) % recent.Length

            table

    /// The table of one ball and arrival law. Immutable, so matches on any thread share it.
    let forLaw
        (ball: BallConfig)
        (arrival: float<meterPerSecond>)
        (gain: float)
        (resolution: float<meter>)
        : PassTable =
        Tables.For(ball, arrival, gain, resolution)

    /// The passes `side` plays, at the pace its tempo asks for.
    let forSide (cfg: BalanceConfig) (world: World) (side: ClubSide) : PassTable =
        forLaw
            cfg.Ball
            (MatchWorld.passArrivalSpeed cfg world side)
            cfg.Actions.PassArrivalSpeedGain
            cfg.Planner.PassTableResolution

/// F4 — a pass is only a real option if it beats the fastest interceptor: the
/// carrier rejects any delivery an opponent can reach before the receiver,
/// plus a configurable risk margin. Pure and deterministic so the decision
/// layer can rely on the verdict, reusing InterceptTable's flight math.
///
/// No function here takes a MatchContext: the only ctx-derived input was the
/// offside line, and it is constant for a whole pass scan, so the decision
/// layer precomputes it once and passes it in — per-candidate recomputation
/// would multiply a linear pass by the team size.
module PassIntercept =

    /// Candidate passes are ground passes, so they are raced with the same rolling-ball model as the team table.
    let passParams
        (intercept: InterceptConfig)
        (movement: MovementConfig)
        (ball: BallConfig)
        : InterceptTable.InterceptParams =
        { Ball = ball
          PlayerSpeedPerSecond = movement.SprintSpeed
          PlayerAcceleration = InterceptTable.bodyAcceleration movement
          ControlRadius = intercept.ControlRadius
          MaxSteps = intercept.PassMaxSteps
          RollTableResolution = intercept.RollTableResolution
          RollTableMaxSpeed = intercept.RollTableMaxSpeed }

    /// Where and how a pass to a teammate is played: the point he is led to, the ground length from the ball to it
    /// and whether it goes through the air. The carrier's verdict on a pass (Decision.passMarginTo) and the pass he
    /// then strikes (Pass.launch) both read this one solution, so the pass that is judged is the pass that is played.
    [<Struct>]
    type PassPlan =
        {
            TargetX: float<meter>
            TargetY: float<meter>
            Length: float
            Lofted: bool
            /// Long enough to go through the air with the ground line open too: `deliver` picks the better of the two.
            Either: bool
            /// Played into the space behind the offside line for the receiver to run onto.
            Through: bool
        }

    /// The pass to `targetSlot` as it would be struck. `laneClear` is the carrier's read of each lane: cognition passes
    /// its own perception, the body the copy the latch handed it.
    let plan
        (cfg: BalanceConfig)
        (world: World)
        (side: ClubSide)
        (targetSlot: int)
        (offsideLine: float<meter>)
        (laneClear: bool[])
        : PassPlan =
        let frame = (MatchWorld.team world side).Frame
        let actions = cfg.Actions
        let originX = world.State.Ball.Position.X
        let originY = world.State.Ball.Position.Y
        let rx = MatchWorld.posX frame targetSlot
        let ry = MatchWorld.posY frame targetSlot
        let dir = MatchMath.goalDirection side
        let onside = float (offsideLine - rx) * dir

        let throughX =
            float (offsideLine + actions.ThroughBallDepth * dir) * dir
            |> min (float (Pitch.HalfLength - actions.ThroughBallKeeperGap))

        let through =
            targetSlot <> 0
            && onside >= 0.0
            && onside <= float actions.ThroughBallBand
            && float rx * dir > float originX * dir
            && throughX - float rx * dir >= float actions.ThroughBallMinRun

        let leadSeconds =
            ((PassTables.forSide cfg world side).At(MatchMath.dist originX originY rx ry)).Seconds

        // A receiver running toward a line is led to a point he can still collect on the pitch; leading him past
        // the line passes the ball out of play.
        let inset = float cfg.Positioning.TargetInset

        let targetX =
            if through then
                throughX * dir * 1.0<meter>
            else
                MatchMath.clamp
                    (-(float Pitch.HalfLength - inset))
                    (float Pitch.HalfLength - inset)
                    (float rx + float frame.VelX.[targetSlot] * leadSeconds)
                * 1.0<meter>

        // A ball in behind is played straight down his side of the pitch; he runs onto it rather than across.
        let targetY =
            if through then
                MatchMath.clamp (-(float Pitch.HalfWidth - inset)) (float Pitch.HalfWidth - inset) (float ry)
                * 1.0<meter>
            else
                MatchMath.clamp
                    (-(float Pitch.HalfWidth - inset))
                    (float Pitch.HalfWidth - inset)
                    (float ry + float frame.VelY.[targetSlot] * leadSeconds)
                * 1.0<meter>

        let length = max (float (MatchMath.dist originX originY targetX targetY)) 0.001

        // An opponent standing on the ground line would cut the pass out; a long enough pass goes over him.
        let laneBlocked =
            let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
            let ax, ay = float originX, float originY
            let lx, ly = float targetX - ax, float targetY - ay
            let length2 = max 1e-6 (lx * lx + ly * ly)
            let radius = float actions.LoftedPassLaneRadius

            let slots = MatchWorld.activeSlots opponents
            let mutable blocked = false
            let mutable i = 0

            while not blocked && i < slots.Length do
                let o = slots[i]
                let ox, oy = float opponents.PosX[o], float opponents.PosY[o]
                let t = ((ox - ax) * lx + (oy - ay) * ly) / length2
                let px, py = ax + t * lx - ox, ay + t * ly - oy
                blocked <- t > 0.1 && t < 0.9 && px * px + py * py < radius * radius
                i <- i + 1

            blocked

        let open' = laneClear.[targetSlot] && not laneBlocked
        let far = length >= float actions.LoftedPassDistance
        let airborne = length >= float actions.LoftedPassMinDistance

        { TargetX = targetX
          TargetY = targetY
          Length = length
          Lofted = far || (airborne && not open')
          Either = airborne && open' && not far
          Through = through }

    /// The binding constraint: steps for the fastest non-GK opponent to reach
    /// the ball. The GK is excluded — a keeper never leaves his line for a
    /// pass interception.
    let interceptorStep (p: InterceptTable.InterceptParams) (world: World) (side: ClubSide) (ball: Spatial) : int =
        let frame = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let mutable best = p.MaxSteps
        let mutable found = false

        for slot in MatchWorld.activeSlots frame do
            if slot <> 0 then
                let s =
                    InterceptTable.stepsToReach p ball (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)

                if s < best then
                    best <- s

                found <- true

        if found then best else p.MaxSteps

    /// Steps for the receiver to get the delivery under control — the number
    /// the fastest interceptor must beat for the pass to be worth playing.
    let passArrivalStep
        (p: InterceptTable.InterceptParams)
        (world: World)
        (side: ClubSide)
        (receiverSlot: int)
        (ball: Spatial)
        : int =
        let frame = (MatchWorld.team world side).Frame
        InterceptTable.stepsToReach p ball (MatchWorld.posX frame receiverSlot) (MatchWorld.posY frame receiverSlot)

    /// The risk premium on a pass: a delivery beyond the offside line is
    /// dangerous on its own, and a diagonal one is the case the judge can get
    /// wrong — so the risk rises exactly at that intersection, nowhere else.
    /// `offsideLine` is precomputed by the caller because it is constant for
    /// the whole pass scan.
    let riskFor
        (cfg: PassInterceptConfig)
        (world: World)
        (side: ClubSide)
        (receiverSlot: int)
        (ball: Spatial)
        (offsideLine: float<meter>)
        : int =
        let frame = (MatchWorld.team world side).Frame
        let rx = MatchWorld.posX frame receiverSlot
        let dir = MatchMath.goalDirection side

        let offside =
            if dir > 0.0 then
                float rx > float offsideLine
            else
                float rx < float offsideLine

        let diagonal = abs (float ball.Vy) > abs (float ball.Vx) * 0.5
        cfg.BaseRisk + (if offside && diagonal then cfg.OffsideCrossRisk else 0)

    /// Steps by which the receiver wins the race, `interceptorStep + risk - passArrivalStep`. The margin is what turns a
    /// coin-flip pass into a safe one. `offsideLine` is precomputed by the
    /// caller (constant within the pass scan).
    let margin
        (cfg: PassInterceptConfig)
        (p: InterceptTable.InterceptParams)
        (world: World)
        (side: ClubSide)
        (receiverSlot: int)
        (ball: Spatial)
        (offsideLine: float<meter>)
        : int =
        // One roll raced by receiver and interceptors alike; the same verdict as interceptorStep/passArrivalStep.
        let rolled = InterceptTable.RolledBalls.Rent(p, ball)
        let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let struct (bodyX, bodyY) = rolled.Bodies opponents.Occupancy.Length
        let mutable count = 0

        for slot in MatchWorld.activeSlots opponents do
            if slot <> 0 then
                bodyX[count] <- float (MatchWorld.posX opponents slot)
                bodyY[count] <- float (MatchWorld.posY opponents slot)
                count <- count + 1

        let interceptor = rolled.FirstArrival(bodyX, bodyY, count, p.MaxSteps)

        let own = (MatchWorld.team world side).Frame

        let arrival =
            rolled.StepsFor(MatchWorld.posX own receiverSlot, MatchWorld.posY own receiverSlot)

        InterceptTable.RolledBalls.Return rolled
        interceptor + riskFor cfg world side receiverSlot ball offsideLine - arrival

    /// A lofted pass cannot be cut out along its path; it is won or lost where it drops. The margin is the steps the
    /// nearest opponent needs to reach the drop point less the steps the receiver needs, less the steps a long ball
    /// gives the defence to close while it is in the air, so a marked target man is a contest, a free one a safe ball
    /// and a ball dropped into a race for space as open as that race.
    let loftedMargin
        (cfg: PassInterceptConfig)
        (p: InterceptTable.InterceptParams)
        (world: World)
        (side: ClubSide)
        (receiverSlot: int)
        (ball: Spatial)
        (dropX: float<meter>)
        (dropY: float<meter>)
        (offsideLine: float<meter>)
        (contestSteps: int)
        : int =
        let own = (MatchWorld.team world side).Frame
        let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let stepSeconds = float (SimulationClock.dt SimulationClock.defaultClock)


        let mutable nearest = System.Double.MaxValue

        for slot in MatchWorld.activeSlots opponents do
            if slot <> 0 then
                nearest <-
                    min
                        nearest
                        (float (
                            MatchMath.dist (MatchWorld.posX opponents slot) (MatchWorld.posY opponents slot) dropX dropY
                        ))

        let opponentSteps =
            if nearest = System.Double.MaxValue then
                p.MaxSteps
            else
                min p.MaxSteps (int (nearest / float p.PlayerSpeedPerSecond / stepSeconds))

        let receiverSteps =
            let distance =
                float (MatchMath.dist (MatchWorld.posX own receiverSlot) (MatchWorld.posY own receiverSlot) dropX dropY)

            min p.MaxSteps (int (distance / float p.PlayerSpeedPerSecond / stepSeconds))

        opponentSteps - receiverSteps
        + riskFor cfg world side receiverSlot ball offsideLine
        - contestSteps

    /// The pass as it is struck, the race it wins or loses and the passer's belief that it arrives. With the line open
    /// and room for the ball to rise, he compares playing it along the ground with playing it over: a rule that sent
    /// every long ball through the air made a quarter of all passes lofted, and half the duels came from them.
    let deliver
        (cfg: BalanceConfig)
        (p: InterceptTable.InterceptParams)
        (world: World)
        (side: ClubSide)
        (passing: float)
        (targetSlot: int)
        (offsideLine: float<meter>)
        (plan: PassPlan)
        : struct (PassPlan * int * float) =
        let e = cfg.ExpectedValue
        let ballX = world.State.Ball.Position.X
        let ballY = world.State.Ball.Position.Y

        let launchSpeed = ((PassTables.forSide cfg world side).At plan.Length).LaunchSpeed

        let launched =
            { X = ballX
              Y = ballY
              Z = 0.0<meter>
              Vx = float (plan.TargetX - ballX) / plan.Length * launchSpeed * 1.0<meterPerSecond>
              Vy = float (plan.TargetY - ballY) / plan.Length * launchSpeed * 1.0<meterPerSecond>
              Vz = 0.0<meterPerSecond> }

        let struct (groundMargin, groundBelief) =
            if plan.Lofted then
                struct (System.Int32.MinValue, -1.0)
            else
                let m = margin cfg.PassIntercept p world side targetSlot launched offsideLine
                struct (m, DecisionValue.passCompletion e passing m)

        // A race lost by more than he would ever accept is no pass at all. Its belief sits at the floor all the same,
        // and compared with it the ball over the rival who cuts the line was never played.
        let toBeat =
            if groundMargin >= e.PassMinimumMargin then
                groundBelief
            else
                -1.0

        // PassAirShare is the most a lofted pass can be worth, so a surer ground pass needs no second race.
        if plan.Lofted || (plan.Either && toBeat < e.PassAirShare) then
            let m =
                loftedMargin
                    cfg.PassIntercept
                    p
                    world
                    side
                    targetSlot
                    launched
                    plan.TargetX
                    plan.TargetY
                    offsideLine
                    cfg.Actions.LoftedPassContestSteps

            let belief = e.PassAirShare * DecisionValue.passCompletion e passing m

            if belief > toBeat then
                struct ({ plan with Lofted = true }, m, belief)
            else
                struct (plan, groundMargin, groundBelief)
        else
            struct (plan, groundMargin, groundBelief)

    /// The receiver wins the race: a positive margin.
    let feasible cfg p world side receiverSlot ball offsideLine =
        margin cfg p world side receiverSlot ball offsideLine > 0
