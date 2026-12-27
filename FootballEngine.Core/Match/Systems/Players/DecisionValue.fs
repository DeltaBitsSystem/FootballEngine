namespace FootballEngine.Core.Match

/// What an option is worth, in goal probability: the chance it adds to the carrier's side scoring minus the chance
/// it gives the opponent. One scale for every kind of action, so a choice between a shot, a pass and a carry is a
/// comparison of numbers that mean the same thing, and skill enters only as the chance an action works.
module DecisionValue =

    /// Chance a possession at this spot ends in a goal for `side`: it falls with distance and, at the same distance,
    /// with how little of the goal the spot sees. Read by distance alone, a ball held on the touchline was believed as
    /// dangerous as one in front of goal, so wide carriers kept it rather than cross. `cover` is the outfield
    /// opponents still goal-side of the spot: the same ball is worth more behind a high line than before a deep block.
    let threat (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) (cover: int) : float =
        let d = MatchMath.distanceToGoal side x y

        e.ThreatFloor
        + e.ThreatPeak
          * exp (-d / float e.ThreatDecay)
          * MatchMath.angleShare side x y ** e.ThreatWidthPower
          * exp (-e.ThreatCover * float cover)

    /// Chance a ball lost at this spot ends in a goal for the opponent of `side`, who meets the `cover` outfield
    /// players `side` has behind it.
    let concession (e: ExpectedValueConfig) (side: ClubSide) (x: float<meter>) (y: float<meter>) (cover: int) : float =
        threat e (MatchWorld.oppOf side) x y cover

    /// Outfield opponents of `side` between `x` and the goal it attacks.
    let coverAhead (world: World) (side: ClubSide) (x: float<meter>) : int =
        let opponent = MatchWorld.team world (MatchWorld.oppOf side)
        let dir = float32 (MatchMath.goalDirection side)
        let line = float32 x * dir
        let slots = MatchWorld.activeSlots opponent.Frame
        let mutable count = 0

        for i = 0 to slots.Length - 1 do
            let s = slots.[i]

            let isKeeper =
                match opponent.GoalkeeperSlot with
                | Some keeper -> keeper = s
                | None -> false

            if not isKeeper && opponent.Frame.PosX.[s] * dir > line then
                count <- count + 1

        count

    /// Outfield players of `side` between `x` and its own goal.
    let coverBehind (world: World) (side: ClubSide) (x: float<meter>) : int =
        coverAhead world (MatchWorld.oppOf side) x

    /// Chance a pass arrives, from the intercept race margin (steps) and the passer's Passing: a good passer
    /// weights and places the ball so the receiver gets it earlier than the race of a plain ball says.
    let passCompletion (e: ExpectedValueConfig) (passing: float) (margin: int) : float =
        let effective =
            float margin - e.PassMarginCentre + e.PassSkillSteps * (passing - 60.0) / 40.0

        e.PassCompletionFloor
        + (e.PassCompletionCeiling - e.PassCompletionFloor)
          / (1.0 + exp (-effective / e.PassMarginScale))

    /// A pass: the receiver's threat if it arrives, the opponent's threat where the lane is cut if it does not.
    let pass
        (e: ExpectedValueConfig)
        (world: World)
        (side: ClubSide)
        (completion: float)
        (fromX: float<meter>)
        (fromY: float<meter>)
        (toX: float<meter>)
        (toY: float<meter>)
        : float =
        let cutX = (fromX + toX) / 2.0

        completion * threat e side toX toY (coverAhead world side toX)
        - (1.0 - completion)
          * concession e side cutX ((fromY + toY) / 2.0) (coverBehind world side cutX)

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
            - e.CarryPressurePenalty * float opponents
            - e.CarryBlockPenalty * float blockers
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

    /// Share of a shot's chance left when `near` opponents press the shooter and `blocked` stand in its lane.
    let shotOpenness (e: ExpectedValueConfig) (near: int) (blocked: int) : float =
        (1.0
         - e.ShotPressureShare * MatchMath.clamp01 (float near / float e.ShotPressureCount))
        * pown (1.0 - e.ShotBlockShare) blocked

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
        (world: World)
        (side: ClubSide)
        (keep: float)
        (x: float<meter>)
        (y: float<meter>)
        : float =
        let ahead = x + e.CarryAdvance * MatchMath.goalDirection side

        keep * threat e side ahead y (coverAhead world side ahead)
        - (1.0 - keep) * concession e side x y (coverBehind world side x)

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
        (world: World)
        (side: ClubSide)
        (crossing: float)
        (x: float<meter>)
        (y: float<meter>)
        : float =
        let met = crossMet e crossing
        let zone = (a.CrossZoneNear + a.CrossZoneFar) / 2.0
        let boxX = MatchMath.goalX side - zone * MatchMath.goalDirection side

        met * e.HeaderConversion
        + (1.0 - met)
          * (e.CrossRetention * threat e side x y (coverAhead world side x)
             - (1.0 - e.CrossRetention)
               * concession e side boxX 0.0<meter> (coverBehind world side boxX))

    /// A clearance gives up the ball but moves the danger: it concedes a share of the opponent's threat here.
    let clear (e: ExpectedValueConfig) (world: World) (side: ClubSide) (x: float<meter>) (y: float<meter>) : float =
        -e.ClearConcession * concession e side x y (coverBehind world side x)

    /// A ball held at this spot: kept, it is worth its threat; the nearest opponent may take it, less so with a
    /// teammate in support.
    /// Chance a ball held with the nearest opponent this far away is lost before the holder's next action.
    let holdLoss (e: ExpectedValueConfig) (nearestOpponent: float) (supported: bool) : float =
        let challenged =
            e.LossNear
            * exp (-nearestOpponent / float e.LossRange)
            * (if supported then 1.0 - e.SupportRelief else 1.0)

        min 1.0 (e.LossFloor + challenged)

    let held
        (e: ExpectedValueConfig)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        (nearestOpponent: float)
        (supported: bool)
        (ahead: int)
        (behind: int)
        : float =
        let loss = holdLoss e nearestOpponent supported
        (1.0 - loss) * threat e side x y ahead - loss * concession e side x y behind
