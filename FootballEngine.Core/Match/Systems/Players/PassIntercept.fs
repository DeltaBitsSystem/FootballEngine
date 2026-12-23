namespace FootballEngine.Core.Match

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
          MaxSteps = intercept.MaxSteps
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
            (BallAero.pass
                cfg.Ball
                (MatchWorld.passArrivalSpeed cfg world side)
                actions.PassArrivalSpeedGain
                (MatchMath.dist originX originY rx ry))
                .Seconds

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

        { TargetX = targetX
          TargetY = targetY
          Length = length
          Lofted =
            length >= float actions.LoftedPassDistance
            || (length >= float actions.LoftedPassMinDistance
                && (laneBlocked || not laneClear.[targetSlot]))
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

    /// The receiver wins the race: a positive margin.
    let feasible cfg p world side receiverSlot ball offsideLine =
        margin cfg p world side receiverSlot ball offsideLine > 0
