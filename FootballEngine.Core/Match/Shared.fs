namespace FootballEngine.Core.Match

open FootballEngine

module FPoint =
    let inline ofXY (x: float) (y: float) : PositionPoint = { X = x; Y = y }
    let inline ofTuple (x: float * float) : PositionPoint = { X = fst x; Y = snd x }

/// Deterministic math shared by every system. Pure and global-free, so the
/// same inputs always yield the same outputs — nothing here can break determinism.
module MatchMath =

    let inline clamp (lo: float) (hi: float) (v: float) : float = min hi (max lo v)

    let clamp01 (v: float) : float = clamp 0.0 1.0 v

    let inline clampF32 (lo: float32) (hi: float32) (v: float32) : float32 = min hi (max lo v)

    /// An angle in radians brought into [-pi, pi), the range a body facing is kept in.
    let wrapAngle (angle: float) =
        let turn = 2.0 * System.Math.PI
        angle - turn * floor ((angle + System.Math.PI) / turn)

    let inline pitchClamp (x: float) (y: float) : float * float =
        clamp (-(float Pitch.HalfLength)) (float Pitch.HalfLength) x,
        clamp (-(float Pitch.HalfWidth)) (float Pitch.HalfWidth) y

    let sigmoid (k: float) (x: float) : float = 1.0 / (1.0 + exp (-k * x))

    let dist (ax: float<meter>) (ay: float<meter>) (bx: float<meter>) (by: float<meter>) : float =
        let dx = float ax - float bx
        let dy = float ay - float by
        sqrt (dx * dx + dy * dy)

    let distF32 (ax: float32) (ay: float32) (bx: float32) (by: float32) : float =
        let dx = float ax - float bx
        let dy = float ay - float by
        sqrt (dx * dx + dy * dy)

    let speedOf (vx: float<meterPerSecond>) (vy: float<meterPerSecond>) : float =
        let vx = float vx
        let vy = float vy
        sqrt (vx * vx + vy * vy)

    let lerp (a: float) (b: float) (t: float) : float = a + (b - a) * t

    let signOf (v: float) : float = if v < 0.0 then -1.0 else 1.0

    /// Home attacks +X (goal at +52.5); away attacks -X.
    let goalX (side: ClubSide) : float<meter> =
        match side with
        | ClubSide.Home -> Pitch.awayGoalX
        | ClubSide.Away -> Pitch.homeGoalX

    let ownGoalX (side: ClubSide) : float<meter> =
        match side with
        | ClubSide.Home -> Pitch.homeGoalX
        | ClubSide.Away -> Pitch.awayGoalX

    let goalDirection (side: ClubSide) : float =
        if side = ClubSide.Home then 1.0 else -1.0

    let distanceToGoal (side: ClubSide) (x: float<meter>) (y: float<meter>) : float = dist x y (goalX side) 0.0<meter>

    /// The angle, in radians, between the two posts of the goal `side` attacks, seen from (x, y): how much of the goal
    /// a shot from there can aim at. It narrows with distance and toward either byline alike.
    let goalAngle (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        let gx = float (goalX side) - float x
        let near = -float Pitch.GoalHalfWidth - float y
        let far = float Pitch.GoalHalfWidth - float y
        abs (atan2 (gx * far - near * gx) (gx * gx + near * far))

    /// The legal ball spot for a restart of `kind` awarded to `side` near (x, y). Idempotent, and the only place a
    /// spot is computed: the award placed a goal kick a metre from where the plan sent its taker, and every kick
    /// was authorized out of reach and cancelled.
    let restartSpot
        (kind: SetPieceKind)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        : float<meter> * float<meter> =
        let towards (value: float<meter>) magnitude =
            if value >= 0.0<meter> then magnitude else -magnitude
        // Half a metre inside the goal line keeps a free kick for an offence on the line playable.
        let fieldX =
            clamp (-(float Pitch.HalfLength - 0.5)) (float Pitch.HalfLength - 0.5) (float x)
            * 1.0<meter>

        match kind with
        | SetPieceKind.KickOff -> 0.0<meter>, 0.0<meter>
        | SetPieceKind.Corner -> goalX side, towards y Pitch.HalfWidth
        | SetPieceKind.ThrowIn -> fieldX, towards y (Pitch.HalfWidth - Pitch.ThrowInInset)
        | SetPieceKind.GoalKick -> ownGoalX side + Pitch.GoalAreaDepth * goalDirection side, 0.0<meter>
        // An indirect kick and a dropped ball are placed where the offence or the stoppage happened, like a free kick.
        | SetPieceKind.FreeKick
        | SetPieceKind.IndirectFreeKick
        | SetPieceKind.DroppedBall ->
            fieldX, clamp (-(float Pitch.HalfWidth)) (float Pitch.HalfWidth) (float y) * 1.0<meter>
        | SetPieceKind.Penalty -> goalX side - Pitch.PenaltySpotDistance * goalDirection side, 0.0<meter>

    /// Whether a pass from (ox, oy) to (rx, ry), followed `overrun` metres past the receiver for a ball he fails to
    /// control, runs into `side`'s own goal area. A ball that starts inside it must leave it: the keeper and his
    /// defenders play it out, never to a man still inside, where a heavy first touch went into the net. Liang-Barsky
    /// clipping of the path against the area's rectangle.
    /// One Liang-Barsky step: the part `(t0, t1)` of a segment left inside the half-plane `p * t <= q`.
    let private clipSegment (p: float) (q: float) (struct (t0: float, t1: float, inside: bool)) =
        if not inside then
            struct (t0, t1, false)
        elif abs p < 1e-12 then
            struct (t0, t1, q >= 0.0)
        else
            let r = q / p
            let t0 = if p < 0.0 then max t0 r else t0
            let t1 = if p < 0.0 then t1 else min t1 r
            struct (t0, t1, t0 <= t1)

    /// Whether a ball within `distance` of the side's goal line runs at its goal: the line it is on crosses the goal
    /// line between the posts.
    let runsAtOwnGoal (side: ClubSide) (distance: float<meter>) (radius: float<meter>) (ball: Spatial) : bool =
        let dir = goalDirection side
        let toward = -(float ball.Vx) * dir
        let gap = float (ball.X - ownGoalX side) * dir

        // Slower than a stroll it is not going in before someone gets to it.
        toward > 1.0
        && gap > 0.0
        && gap <= float distance
        && abs (float ball.Y + float ball.Vy / toward * gap)
           <= float (Pitch.GoalHalfWidth + radius)

    let passEntersOwnGoalArea
        (side: ClubSide)
        (ox: float<meter>)
        (oy: float<meter>)
        (rx: float<meter>)
        (ry: float<meter>)
        (overrun: float<meter>)
        (lineOverrun: float<meter>)
        : bool =
        let line = float (ownGoalX side)
        let edge = line + goalDirection side * float Pitch.GoalAreaDepth
        let xMin, xMax = min line edge, max line edge
        let yMax = float Pitch.GoalAreaHalfWidth
        let length = max 1e-6 (dist ox oy rx ry)
        let ox, oy = float ox, float oy
        let ux, uy = (float rx - ox) / length, (float ry - oy) / length
        let inside = ox >= xMin && ox <= xMax && abs oy <= yMax

        // Missed by its man and still rolling, it goes behind for a corner: three a match were given away like that.
        let runsBehind =
            (ox + ux * (length + float lineOverrun) - line) * goalDirection side < 0.0

        if runsBehind then
            true
        elif inside then
            let ex, ey = float rx, float ry

            ux * goalDirection side < 0.0 || (ex >= xMin && ex <= xMax && abs ey <= yMax)
        else
            let reach = length + float overrun
            let dx, dy = ux * reach, uy * reach
            let span = struct (0.0, 1.0, true)
            let span = clipSegment -dx (ox - xMin) span
            let span = clipSegment dx (xMax - ox) span
            let span = clipSegment -dy (oy + yMax) span
            let struct (_, _, crosses) = clipSegment dy (yMax - oy) span
            crosses

    /// The goal angle seen from here as a share of the angle seen from the same distance straight in front of goal:
    /// 1 in the centre, falling toward the touchline and the byline, where the same distance holds less of the goal.
    let angleShare (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        let d = max 0.1 (dist x y (goalX side) 0.0<meter>)
        let central = 2.0 * atan (float Pitch.GoalHalfWidth / d)
        clamp01 (goalAngle side x y / central)

    /// The believed chance a shot scores, one formula for the carrier, the planner and the strike: the goal angle the
    /// shooter sees (`goalAngle`), the distance the ball has to fly, his skill (60 is average) and the share of the chance
    /// that pressure, bodies in the lane and his own stance leave open. The angle alone cannot carry the distance: it
    /// halves from 25 m to 50 m, where the chance of beating a keeper all but vanishes.
    let xGFrom (e: ExpectedValueConfig) (angle: float) (distance: float) (finishing: float) (openness: float) : float =
        let finisher =
            e.ShotFinishingFloor + (1.0 - e.ShotFinishingFloor) * finishing / 60.0

        clamp01 (
            e.ShotChanceScale
            * (max 0.0 angle ** e.ShotChanceAnglePower)
            * exp (-distance / float e.ShotReach)
            * finisher
            * openness
        )

/// Every system reads positions/teams through here so derived concepts
/// (nearest opponent, offside line, ball carrier) are computed identically everywhere.
module MatchWorld =
    /// A throw-in is held in the hands until its release: the ball neither falls nor leaves the pitch meanwhile.
    let holdsThrow (ball: BallState) : bool =
        match ball.PendingStrike with
        | Some pending -> pending.Impulse.StrikeKind = StrikeKind.Restart SetPieceKind.ThrowIn
        | None -> false

    /// Law 8.2: the referee holds a dropped ball until the restart is authorized; then it falls under its own physics.
    let holdsDrop (world: World) : bool =
        match world.State.Flow with
        | MatchFlow.Restart restart when restart.Kind = SetPieceKind.DroppedBall ->
            match restart.Phase with
            | RestartPhase.Awarded
            | RestartPhase.Positioning -> true
            | _ -> false
        | _ -> false

    let isActiveSlot occupancy =
        match occupancy with
        | OccupancyKind.Active _ -> true
        | OccupancyKind.Sidelined _ -> false


    let team (world: World) (side: ClubSide) : TeamWorld =
        if side = ClubSide.Home then world.Home else world.Away

    /// Both sides in the order every pass runs them. One shared array: per-tick loops over `[| Home; Away |]`
    /// allocated it each time.
    let sides: ClubSide[] = [| ClubSide.Home; ClubSide.Away |]

    /// Runs a team-by-team cognition pass for both teams, the away half on the match's lane thread when it has
    /// one. Only for passes that write their own team alone: swapping the order leaves such a match unchanged,
    /// which is what makes running them at once safe. Inline so the single-thread path, which is every tick of a
    /// match without lanes, calls the pass directly instead of allocating a closure around it.
    let inline bothTeams (world: World) ([<InlineIfLambda>] pass: ClubSide -> unit) =
        match world.Cognition.Lanes with
        | ValueSome lanes ->
            lanes.Start(fun () -> pass ClubSide.Away)

            try
                pass ClubSide.Home
            finally
                lanes.Join()
        | ValueNone ->
            pass ClubSide.Home
            pass ClubSide.Away

    let oppOf (side: ClubSide) : ClubSide =
        if side = ClubSide.Home then
            ClubSide.Away
        else
            ClubSide.Home

    let lineup (ctx: MatchContext) (side: ClubSide) : Lineup =
        if side = ClubSide.Home then
            ctx.HomeLineup
        else
            ctx.AwayLineup

    /// The slot of a player, or -1: per-tick callers look players up for every restart target and must not
    /// allocate an option each time.
    let slotIndex (ctx: MatchContext) (side: ClubSide) (pid: PlayerId) : int =
        let profiles = (lineup ctx side).Profiles
        let mutable found = -1
        let mutable i = 0

        while found < 0 && i < profiles.Length do
            if profiles.[i].Id = pid then
                found <- i

            i <- i + 1

        found

    let slotOf (ctx: MatchContext) (side: ClubSide) (pid: PlayerId) : int voption =
        match slotIndex ctx side pid with
        | -1 -> ValueNone
        | slot -> ValueSome slot

    /// The side whose lineup holds the player; a voption so the per-tick callers allocate nothing.
    let sideOfPlayer (ctx: MatchContext) (pid: PlayerId) : ClubSide voption =
        if slotIndex ctx ClubSide.Home pid >= 0 then
            ValueSome ClubSide.Home
        elif slotIndex ctx ClubSide.Away pid >= 0 then
            ValueSome ClubSide.Away
        else
            ValueNone

    let profileOf (ctx: MatchContext) (side: ClubSide) (slot: int) : PlayerProfile = (lineup ctx side).Profiles.[slot]

    /// How far a side's tempo stands from the neutral one: -1 at the lowest, 1 at the highest. Both halves of a tick
    /// read it, so it is the tempo the tick began with and never one the bench is changing meanwhile.
    let tempoShift (world: World) (side: ClubSide) : float =
        (float (team world side).Latched.Tempo - 0.5) * 2.0

    /// The pace a side's ground passes arrive at. What a player expects of a pass and how he strikes it both read it
    /// here, so nobody plans a pass he would not hit.
    let passArrivalSpeed (config: BalanceConfig) (world: World) (side: ClubSide) : float<meterPerSecond> =
        config.Actions.PassArrivalSpeed
        * (1.0 + config.TacticalTradeoffs.TempoPassSpeed * tempoShift world side)

    let isActive (frame: TeamFrame) (slot: int) : bool =
        match frame.Occupancy.[slot] with
        | OccupancyKind.Active _ -> true
        | _ -> false

    let activeSlots (frame: TeamFrame) : int[] =
        let cache = frame.ActiveCache

        if cache.ComputedFor <> cache.Revision then
            cache.Slots <-
                [| for i in 0 .. frame.Occupancy.Length - 1 do
                       match frame.Occupancy.[i] with
                       | OccupancyKind.Active s -> yield s
                       | _ -> () |]

            cache.ComputedFor <- cache.Revision

        cache.Slots

    let posX (frame: TeamFrame) (slot: int) : float<meter> = float frame.PosX.[slot] * 1.0<meter>

    let posY (frame: TeamFrame) (slot: int) : float<meter> = float frame.PosY.[slot] * 1.0<meter>

    let position (frame: TeamFrame) (slot: int) : Spatial =
        { X = posX frame slot
          Y = posY frame slot
          Z = 0.0<meter>
          Vx = float frame.VelX.[slot] * 1.0<meterPerSecond>
          Vy = float frame.VelY.[slot] * 1.0<meterPerSecond>
          Vz = 0.0<meterPerSecond> }

    /// The carrier as a struct tuple voption, so per-tick callers allocate nothing.
    let ballCarrier (ctx: MatchContext) (world: World) : struct (ClubSide * int * PlayerId) voption =
        match world.State.Ball.Control with
        | BallControl.Controlled(side, pid) ->
            let slot = slotIndex ctx side pid

            if slot >= 0 then
                ValueSome(struct (side, slot, pid))
            else
                ValueNone
        | _ -> ValueNone

    /// Slot of the player who reaches a loose ball first, or -1 if none. Value return avoids `Some` boxing in hot loops.
    let looseBallChaserSlot (world: World) (side: ClubSide) : int =
        let team = team world side
        let frame = team.Frame
        let ball = world.State.Ball.Position
        let bx = float ball.X
        let by = float ball.Y
        let mutable bestStep = System.Int32.MaxValue
        let mutable bestDistSq = System.Double.MaxValue
        let mutable bestSlot = -1
        let ownGoalX = float (MatchMath.ownGoalX side)
        // A keeper claims loose balls in his own box, where he may use his hands; outside it he keeps the goal.
        let keeperMayClaim =
            abs (bx - ownGoalX) <= float Pitch.PenaltyAreaDepth
            && abs by <= float Pitch.PenaltyAreaHalfWidth

        let active = activeSlots frame
        let roles = frame.SlotRoles
        let steps = team.Intercept.SlotSteps
        let posX = frame.PosX
        let posY = frame.PosY

        for i = 0 to active.Length - 1 do
            let slot = active.[i]

            if keeperMayClaim || roles.[slot] <> SlotRole.Goalkeeper then
                let step = steps.[slot]

                if step < bestStep then
                    let dx = bx - float posX.[slot]
                    let dy = by - float posY.[slot]
                    bestStep <- step
                    bestDistSq <- dx * dx + dy * dy
                    bestSlot <- slot
                elif step = bestStep then
                    let dx = bx - float posX.[slot]
                    let dy = by - float posY.[slot]
                    let distSq = dx * dx + dy * dy

                    if distSq < bestDistSq || (distSq = bestDistSq && slot < bestSlot) then
                        bestDistSq <- distSq
                        bestSlot <- slot

        bestSlot

    let looseBallChaser (world: World) (side: ClubSide) : int option =
        let bestSlot = looseBallChaserSlot world side
        if bestSlot < 0 then None else Some bestSlot

    /// The strike a touch by `actor` leaves behind: a restart kick survives only while its taker keeps touching.
    let touchStrike (ball: BallState) (actor: PlayerId) : StrikeKind option =
        if ball.LastTouch = Some actor then
            ball.LastStrike
        else
            None

    /// The side in possession in live play: the carrier's, or the passer's while his pass is on its way. A defence that
    /// read a pass in flight as nobody's ball dropped every mark each time the ball was moved.
    let sideInPossession (ctx: MatchContext) (world: World) : ClubSide voption =
        match ballCarrier ctx world, world.State.Ball.Trajectory with
        | ValueSome(struct (owner, _, _)), _ -> ValueSome owner
        | ValueNone, Some(TrajectoryIntent.Aimed(passer, _, _)) -> sideOfPlayer ctx passer
        | _ -> ValueNone

    /// Restarts the count of how long the ball has been with one man when another has touched it.
    let trackHolder (world: World) : unit =
        let ball = world.State.Ball

        match ball.LastTouch with
        | Some toucher ->
            let same =
                match ball.HeldBy with
                | ValueSome holder -> holder = toucher
                | ValueNone -> false

            if not same then
                ball.HeldBy <- ValueSome toucher
                ball.HeldSince <- world.State.Tick
        | None -> ball.HeldBy <- ValueNone

    /// Whether the ball comes from a team-mate's deliberate kick or throw, which `side`'s keeper may not handle
    /// (Law 12.2). A header, a clearance or anything that touched another player since is his to take.
    let handsBarred (ctx: MatchContext) (world: World) (side: ClubSide) : bool =
        let ball = world.State.Ball

        match ball.Impulse with
        | Some strike when
            ball.LastTouch = Some strike.ActorId
            && sideOfPlayer ctx strike.ActorId = ValueSome side
            ->
            (match strike.StrikeKind with
             | StrikeKind.Pass
             | StrikeKind.Cross
             | StrikeKind.Restart _ -> true
             | StrikeKind.Clearance
             | StrikeKind.Shot
             | StrikeKind.Header -> false)
        | _ -> false

    /// Seconds the ball has been with the man who has it.
    let heldFor (world: World) : float =
        let ball = world.State.Ball

        match ball.HeldBy with
        | ValueSome _ ->
            float (max 0<subtick> (world.State.Tick - ball.HeldSince))
            / float SimulationClock.defaultClock.SubTicksPerSecond
        | ValueNone -> 0.0

    let lastTouchSide (ctx: MatchContext) (world: World) : ClubSide voption =
        match world.State.Ball.LastTouch with
        | Some pid -> sideOfPlayer ctx pid
        | None -> ValueNone

    let nearestActive
        (world: World)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        (maxDist: float)
        : (int * float) option =
        let frame = (team world side).Frame
        let mutable bestSlot = -1
        let mutable bestD = maxDist

        for slot in activeSlots frame do
            let d = MatchMath.dist x y (posX frame slot) (posY frame slot)

            if d < bestD then
                bestD <- d
                bestSlot <- slot

        if bestSlot < 0 then None else Some(bestSlot, bestD)

    /// Distance to the closest opponent is the core pressure signal: duels,
    /// shot blocking and perception all judge urgency from it.
    let nearestOpponent
        (world: World)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        (maxDist: float)
        : int option =
        let frame = (team world (oppOf side)).Frame
        let mutable best = -1
        let mutable bestD = maxDist

        for slot in activeSlots frame do
            let d = MatchMath.dist x y (posX frame slot) (posY frame slot)

            if d < bestD then
                bestD <- d
                best <- slot

        if best < 0 then None else Some best

    /// Crowding count: how many opponents press the point. Decisions that weigh
    /// space vs. pressure (shots, dribbles, GK distribution, fouls) rely on it.
    let opponentsNear (world: World) (side: ClubSide) (x: float<meter>) (y: float<meter>) (maxDist: float) : int =
        let frame = (team world (oppOf side)).Frame
        let mutable count = 0

        for slot in activeSlots frame do
            if MatchMath.dist x y (posX frame slot) (posY frame slot) <= maxDist then
                count <- count + 1

        count

    /// Last defending line X of a team (max X for Home defending away-goal... uses side of the DEFENDERS).
    /// For attackers of `attackSide`: their offside line is the deepest opponent (excluding GK) X toward their own goal.
    let offsideLine (world: World) (attackSide: ClubSide) : float<meter> =
        let frame = (team world (oppOf attackSide)).Frame
        let active = activeSlots frame
        let posX = frame.PosX
        // Nobody is offside in his own half, so the fold starts at halfway; starting at either goal line left one
        // side's attack with a line it could never pass.
        let mutable line = 0.0f

        if MatchMath.goalDirection attackSide > 0.0 then
            for i = 0 to active.Length - 1 do
                let slot = active.[i]

                if slot <> 0 then
                    let x = posX.[slot]

                    if x > line then
                        line <- x
        else
            for i = 0 to active.Length - 1 do
                let slot = active.[i]

                if slot <> 0 then
                    let x = posX.[slot]

                    if x < line then
                        line <- x

        float line * 1.0<meter>

    /// Every ball write goes through this helper.
    let updateBall (world: World) (f: BallState -> BallState) : unit =
        let next = f world.State.Ball

        if not (obj.ReferenceEquals(world.State.Ball, next)) then
            world.State.Ball <- next

    let placeDeadBall (world: World) (spot: Vec2) : unit =
        updateBall world (fun ball ->
            { ball with
                Position =
                    { X = spot.X
                      Y = spot.Y
                      Z = 0.0<meter>
                      Vx = 0.0<meterPerSecond>
                      Vy = 0.0<meterPerSecond>
                      Vz = 0.0<meterPerSecond> }
                Spin =
                    { X = 0.0<radianPerSecond>
                      Y = 0.0<radianPerSecond>
                      Z = 0.0<radianPerSecond> }
                FootMotion = None
                PendingStrike = None
                Control = BallControl.Free
                Trajectory = None
                LastTouch = None
                LastStrike = None
                StationarySince = None
                GKHoldSince = None
                ArrivalGate = None
                PreviousPosition = ValueNone
                Impulse = None })

/// The stride clock shared by body integration, which advances it, and ball carrying, which times touches on it.
module Gait =
    /// Cycles per second (two steps each), or zero when the legs do not cycle.
    let cyclesPerSecond (gait: GaitConfig) (morphology: PhysicalMorphology) speed =
        if speed <= float gait.StandingSpeed then
            0.0
        else
            let leg = float (morphology.ThighLength + morphology.ShinLength)

            0.5
            * min gait.StepFrequencyMax (gait.StepFrequencyBase + gait.StepFrequencyPerSpeed * speed)
            * sqrt (float gait.ReferenceLegLength / leg)

    let inline wrap (phase: float) =
        if phase >= 0.0 && phase < 1.0 then phase
        elif phase >= 1.0 && phase < 2.0 then phase - 1.0
        else phase - floor phase

    /// The foot that swings under the body when the phase passes `phase`: the left foot supports the first half.
    let swingFoot phase =
        if wrap phase < 0.5 then
            ContactFoot.Right
        else
            ContactFoot.Left

/// The stands the officials move to. The stepper moves them there and the restart controller waits for them, so
/// both read one definition.
module OfficialStand =
    /// Beside the dropped-ball spot, on the side away from the receiving side's own goal: the receiver steps in to
    /// the ball from his own half, facing play, and takes it from the referee's hands. The stand is fixed for the
    /// whole restart. Placing it opposite the receiver's current position swung it round the spot as he arrived on
    /// it, and left the referee holding the ball out half a metre from where he should stand.
    let drop (ctx: MatchContext) (_: World) (restart: RestartState) : struct (float * float) =
        let reach = float ctx.Config.Referee.RefereeDropReach
        let sx, sy = float restart.Spot.X, float restart.Spot.Y

        let struct (ux, uy) =
            if float (MatchMath.ownGoalX restart.Side) >= sx then
                struct (-1.0, 0.0)
            else
                struct (1.0, 0.0)

        let x, y = MatchMath.pitchClamp (sx + ux * reach) (sy + uy * reach)
        struct (x, y)

    let atDrop (ctx: MatchContext) (world: World) (restart: RestartState) =
        let struct (x, y) = drop ctx world restart

        let dx, dy =
            x - float world.Officials.Referee.X, y - float world.Officials.Referee.Y

        sqrt (dx * dx + dy * dy) <= float ctx.Config.Referee.RefereeDropTolerance
