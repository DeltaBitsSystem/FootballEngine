namespace FootballEngine.Core.Match

/// What an option is worth, in goal probability: the chance it adds to the carrier's side scoring minus the chance
/// it gives the opponent. One scale for every kind of action, so a choice between a shot, a pass and a carry is a
/// comparison of numbers that mean the same thing, and skill enters only as the chance an action works.
module DecisionValue =

    /// Chance a possession at this spot ends in a goal for `side`: it falls with distance and, at the same distance,
    /// with how little of the goal the spot sees. Read by distance alone, a ball held on the touchline was believed as
    /// dangerous as one in front of goal, so wide carriers kept it rather than cross.
    let threatFormula (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        let d = MatchMath.distanceToGoal side x y

        e.ThreatFloor
        + e.ThreatPeak
          * exp (-d / float e.ThreatDecay)
          * MatchMath.angleShare side x y ** e.ThreatWidthPower

    [<Literal>]
    let private ThreatCellsPerMetre = 2.0

    let private threatColumns =
        int (2.0 * float Pitch.HalfLength * ThreatCellsPerMetre) + 2

    let private threatRows = int (float Pitch.HalfWidth * ThreatCellsPerMetre) + 2

    /// The threat of every half metre of the pitch for the side attacking the right goal, with y mirrored.
    [<Sealed; AllowNullLiteral>]
    type private ThreatMap(e: ExpectedValueConfig) =
        let cells =
            Array.init (threatColumns * threatRows) (fun i ->
                let x = float (i / threatRows) / ThreatCellsPerMetre - float Pitch.HalfLength

                let y = float (i % threatRows) / ThreatCellsPerMetre
                let goal = float (MatchMath.goalX ClubSide.Home)
                threatFormula e ClubSide.Home ((if goal > 0.0 then x else -x) * 1.0<meter>) (y * 1.0<meter>))

        member _.Config = e
        member _.Cells = cells

    let private threatMaps =
        System.Runtime.CompilerServices.ConditionalWeakTable<ExpectedValueConfig, ThreatMap>()

    // The map last asked for, ahead of the weak table: a match asks for the same one hundreds of times a decision.
    let mutable private latestThreatMap: ThreatMap = null

    let private threatMapFor (e: ExpectedValueConfig) =
        let latest = latestThreatMap

        if not (isNull latest) && obj.ReferenceEquals(latest.Config, e) then
            latest
        else
            let map = threatMaps.GetValue(e, (fun e -> ThreatMap e))
            latestThreatMap <- map
            map

    /// `threatFormula` read from a map of the pitch. The planner prices every state it visits twice, and the angles
    /// and powers of the formula were a quarter of the time of a decision.
    let threat (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        let towards =
            if MatchMath.goalX side > 0.0<meter> then
                float x
            else
                -(float x)

        let column = (towards + float Pitch.HalfLength) * ThreatCellsPerMetre
        let row = abs (float y) * ThreatCellsPerMetre

        if
            column >= 0.0
            && column < float (threatColumns - 1)
            && row < float (threatRows - 1)
        then
            let cells = (threatMapFor e).Cells
            let c, r = int column, int row
            let fc, fr = column - float c, row - float r
            let i = c * threatRows + r
            let j = i + threatRows
            let near = cells[i] + (cells[i + 1] - cells[i]) * fr
            let far = cells[j] + (cells[j + 1] - cells[j]) * fr
            near + (far - near) * fc
        else
            threatFormula e side x y

    /// The men between a ball and what it can become: the outfield opponents goal side of it, how far the nearest one of
    /// all is, and how many seconds they have had to settle around the man who has it.
    [<Struct>]
    type Guard =
        { GoalSide: int
          Nearest: float
          Held: float }

    /// The threat of a ball at this spot with these men in its way. Distance alone called a man ringed by ten defenders
    /// as dangerous as one through on goal, so nobody looked for the free man.
    let threatAgainst (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) (guard: Guard) =
        MatchMath.clamp01 (
            threat e side x y
            * exp (
                e.ThreatOpen
                - e.ThreatGoalSide * float guard.GoalSide
                - e.ThreatPressed * exp (-guard.Nearest / float e.PressureRadius)
                - e.ThreatHeld * (1.0 - exp (-guard.Held / float e.ThreatSettleTime))
            )
        )

    /// The men in the way of a ball at (x, y), as they stand now, for a man who has had it `held` seconds.
    let guardAt (world: World) (side: ClubSide) (x: float<meter>) (y: float<meter>) (held: float) : Guard =
        let opponent = MatchWorld.team world (MatchWorld.oppOf side)
        let frame = opponent.Frame
        let goal = float (MatchMath.goalX side)
        let bx, by = float x, float y
        let ball = (goal - bx) * (goal - bx) + by * by

        let keeper =
            match opponent.GoalkeeperSlot with
            | Some slot -> slot
            | None -> -1

        let mutable goalSide = 0
        let mutable nearest = System.Double.PositiveInfinity

        for s in 0 .. frame.PosX.Length - 1 do
            if MatchWorld.isActiveSlot frame.Occupancy[s] then
                let ox, oy = float frame.PosX[s], float frame.PosY[s]
                let dx, dy = ox - bx, oy - by
                nearest <- min nearest (dx * dx + dy * dy)

                if s <> keeper && (goal - ox) * (goal - ox) + oy * oy < ball then
                    goalSide <- goalSide + 1

        { GoalSide = goalSide
          Nearest = sqrt nearest
          Held = held }

    /// Chance a ball lost at this spot ends in a goal for the opponent of `side`.
    let concession (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        threat e (MatchWorld.oppOf side) x y

    /// Chance a pass arrives, from the intercept race margin (steps) and the passer's Passing: a good passer
    /// weights and places the ball so the receiver gets it earlier than the race of a plain ball says. The rise is not
    /// symmetric: a lost race is lost by any margin, the first ticks won are worth the most and the rest add slowly.
    let passCompletion (e: ExpectedValueConfig) (passing: float) (margin: int) : float =
        let effective =
            max 0.0 (float margin - e.PassMarginStart + e.PassSkillSteps * (passing - 60.0) / 40.0)

        e.PassCompletionFloor
        + (e.PassCompletionCeiling - e.PassCompletionFloor)
          * (effective / (effective + e.PassMarginScale))

    /// A pass: the receiver's threat if it arrives, the opponent's threat where the lane is cut if it does not.
    let pass
        (e: ExpectedValueConfig)
        (side: ClubSide)
        (completion: float)
        (fromX: float<meter>)
        (fromY: float<meter>)
        (toX: float<meter>)
        (toY: float<meter>)
        (guard: Guard)
        : float =
        completion * threatAgainst e side toX toY guard
        - (1.0 - completion)
          * concession e side ((fromX + toX) / 2.0) ((fromY + toY) / 2.0)

    /// Chance a carry survives the nearest opponent, the others closing in and those standing in its path.
    let carryKeep
        (e: ExpectedValueConfig)
        (dribbling: float)
        (tackling: float)
        (opponents: int)
        (blockers: int)
        : float =
        MatchMath.clamp01 (
            e.CarryKeepBase + e.CarrySkillWeight * (dribbling - tackling)
            // Men in his way cost him the ball only with one of them near enough to take it: counted alone, they made a
            // carrier in the open fear a loss twice as often as it came.
            - (if opponents = 0 then
                   0.0
               else
                   e.CarryPressurePenalty * float opponents ** e.CarryCrowdPower
                   + e.CarryBlockPenalty * float blockers)
        )

    /// A body at (ox, oy) moved `closing` metres straight toward the ball at (bx, by), stopping on it.
    let closedOn (bx: float) (by: float) (ox: float) (oy: float) (closing: float) : struct (float * float) =
        if closing <= 0.0 then
            struct (ox, oy)
        else
            let dx, dy = bx - ox, by - oy
            let d = sqrt (dx * dx + dy * dy)

            if d <= closing then
                struct (bx, by)
            else
                struct (ox + dx / d * closing, oy + dy / d * closing)

    /// Whether a body at (ox, oy) stands inside the triangle from the ball at (x, y) to the posts, widened by
    /// ShotBlockBodyWidth. One rule for the carrier's shot, the planner's projected shots and the tests.
    let inShotLane (e: ExpectedValueConfig) (side: ClubSide) (x: float) (y: float) (ox: float) (oy: float) : bool =
        let dir = MatchMath.goalDirection side
        let depth = (float (MatchMath.goalX side) - x) * dir

        if depth <= 0.0 then
            false
        else
            let t = (ox - x) * dir / depth
            let half = float Pitch.GoalHalfWidth
            let body = float e.ShotBlockBodyWidth

            t > 0.0
            && t < 1.0
            && oy > y + (-half - y) * t - body
            && oy < y + (half - y) * t + body

    /// What is at stake where the ball is: the goal it can lead to and the one its loss can cost. Style and misjudgement
    /// are shares of it, so they weigh the same in the box as on the halfway line.
    let stake (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        threat e side x y + concession e side x y

    /// The skill a shot from this distance is struck with: Finishing close in, LongShots from range.
    let shotSkill (a: ActionsConfig) (p: PlayerProfile) (distance: float) : float =
        let near, far = float a.ShotSideFootDistance, float a.ShotInstepDistance
        let range = MatchMath.clamp01 ((distance - near) / (far - near))
        float p.Finishing + (float p.LongShots - float p.Finishing) * range

    /// Share of a shot's chance left when `near` opponents press the shooter, `blocked` stand in its lane and the goal is
    /// `turn` radians away from where his body faces.
    let shotOpenness (e: ExpectedValueConfig) (near: int) (blocked: int) (turn: float) : float =
        (1.0
         - e.ShotPressureShare * MatchMath.clamp01 (float near / float e.ShotPressureCount))
        * pown (1.0 - e.ShotBlockShare) blocked
        * (1.0 - e.ShotTurnShare * (1.0 - cos turn) / 2.0)

    /// Outfield opponents inside the shot lane from (x, y).
    let shotBlockers
        (e: ExpectedValueConfig)
        (world: World)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        : int =
        let opponent = MatchWorld.team world (MatchWorld.oppOf side)
        let mutable count = 0

        for s in MatchWorld.activeSlots opponent.Frame do
            // A match on the option, not `<> Some s`: the comparison boxed a new option per opponent.
            let isKeeper =
                match opponent.GoalkeeperSlot with
                | Some keeper -> keeper = s
                | None -> false

            if
                not isKeeper
                && inShotLane
                    e
                    side
                    (float x)
                    (float y)
                    (float (MatchWorld.posX opponent.Frame s))
                    (float (MatchWorld.posY opponent.Frame s))
            then
                count <- count + 1

        count

    /// Opponents inside a 45° half-angle cone toward goal, within CarryBlockRange.
    let blockers (e: ExpectedValueConfig) (world: World) (side: ClubSide) (x: float<meter>) (y: float<meter>) : int =
        let opp = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
        let dir = MatchMath.goalDirection side
        let mutable count = 0

        for s in MatchWorld.activeSlots opp do
            let ahead = (MatchWorld.posX opp s - x) * dir
            let lateral = abs (MatchWorld.posY opp s - y)

            if ahead > 0.0<meter> && ahead < e.CarryBlockRange && lateral < ahead then
                count <- count + 1

        count

    let carry
        (e: ExpectedValueConfig)
        (side: ClubSide)
        (keep: float)
        (x: float<meter>)
        (y: float<meter>)
        (guard: Guard)
        : float =
        let ahead = x + e.CarryAdvance * MatchMath.goalDirection side
        keep * threatAgainst e side ahead y guard - (1.0 - keep) * concession e side x y

    /// The attacker a cross from `slot` would be aimed at: the one nearest goal and the delivery spot, finishers
    /// first; -1 when nobody is there. The decision and the delivery share it, so a cross is only chosen when the
    /// delivery has someone to find.
    /// Whether a player on the ball at (x, y) is in a crossing position: out wide and in the final third.
    let crossPosition (a: ActionsConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) : bool =
        let depth = (MatchMath.goalX side - x) * MatchMath.goalDirection side
        abs y >= a.CrossMinWidth && depth <= a.CrossMaxDepth

    /// The team-mate a cross is played to and the point it is aimed at: the nearest spot of the delivery zone to him,
    /// so the ball is put where a header can be aimed at goal and he attacks it there. Nobody within reach of the zone
    /// leaves no target.
    let crossTarget
        (ctx: MatchContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        : struct (int * float<meter> * float<meter>) =
        let a = ctx.Config.Actions
        let frame = (MatchWorld.team world side).Frame
        let goal = MatchMath.goalX side
        let dir = MatchMath.goalDirection side
        let mutable bestSlot = -1
        let mutable bestScore = 0.0
        let mutable aimX = 0.0<meter>
        let mutable aimY = 0.0<meter>

        for s2 in MatchWorld.activeSlots frame do
            if s2 <> slot && s2 <> 0 then
                let rx = MatchWorld.posX frame s2
                let ry = MatchWorld.posY frame s2

                let depth =
                    MatchMath.clamp (float a.CrossZoneNear) (float a.CrossZoneFar) (float ((goal - rx) * dir))

                let zx = goal - depth * 1.0<meter> * dir

                let zy =
                    MatchMath.clamp (-(float a.CrossZoneHalfWidth)) (float a.CrossZoneHalfWidth) (float ry)
                    * 1.0<meter>

                let toZone = MatchMath.dist zx zy rx ry

                if toZone < float a.CrossTargetRadius then
                    let p = MatchWorld.profileOf ctx side s2
                    let aerial = (float p.Heading + float p.JumpingReach) / 200.0

                    let score =
                        float a.CrossTargetRadius - toZone + float a.CrossTargetSkillWeight * aerial

                    if score > bestScore then
                        bestScore <- score
                        bestSlot <- s2
                        aimX <- zx
                        aimY <- zy

        struct (bestSlot, aimX, aimY)

    /// Chance a cross by a player of this Crossing is first touched by a team-mate.
    let crossMet (e: ExpectedValueConfig) (crossing: float) : float =
        MatchMath.clamp01 (e.CrossBaseSuccess * crossing / 60.0)

    /// A cross met by a teammate is a header at goal. One nobody meets is still the attack's ball some of the time,
    /// worth about what holding it here was; otherwise it is the opponent's ball in their own box.
    let cross
        (e: ExpectedValueConfig)
        (a: ActionsConfig)
        (side: ClubSide)
        (crossing: float)
        (x: float<meter>)
        (y: float<meter>)
        (guard: Guard)
        : float =
        let met = crossMet e crossing
        let zone = (a.CrossZoneNear + a.CrossZoneFar) / 2.0
        let boxX = MatchMath.goalX side - zone * MatchMath.goalDirection side

        met * e.HeaderConversion
        + (1.0 - met)
          * (e.CrossRetention * threatAgainst e side x y guard
             - (1.0 - e.CrossRetention) * concession e side boxX 0.0<meter>)

    /// A clearance gives up the ball but moves the danger: it concedes a share of the opponent's threat here.
    let clear (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        -e.ClearConcession * concession e side x y

    /// A ball held at this spot: kept, it is worth its threat; the nearest opponent may take it, less so with a
    /// teammate in support.
    /// Chance a ball held with the nearest opponent this far away is lost before the holder's next action.
    let holdLoss (e: ExpectedValueConfig) (nearestOpponent: float) (supported: bool) : float =
        let challenged =
            e.LossNear * max 0.0 (1.0 - nearestOpponent / float e.LossReach)
            / (1.0 + nearestOpponent / float e.LossRange)
            * (if supported then 1.0 - e.SupportRelief else 1.0)

        min 1.0 (e.LossFloor + challenged)

    let held
        (e: ExpectedValueConfig)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        (guard: Guard)
        (supported: bool)
        : float =
        let loss = holdLoss e guard.Nearest supported
        (1.0 - loss) * threatAgainst e side x y guard - loss * concession e side x y
