namespace FootballEngine.Core.Match

open FootballEngine

/// Pure planning and law validation for restarts. The controller publishes one
/// result and every later system reads that result; no plan is rebuilt from
/// moving intent or player positions.
module RestartPlanner =

    type PlanError =
        | NoExecutor
        | InvalidSpot of string
        | InvalidTargets of string list

    /// A taker whose mark leaves the ball out of his reach stands back there and must run up to it.
    let needsRunUp (ctx: MatchContext) (plan: RestartPlan) : bool =
        // The receiver waits clear of the referee and steps in once the dropped ball has landed.
        plan.Kind = SetPieceKind.DroppedBall
        || (plan.Kind <> SetPieceKind.ThrowIn
            && plan.Targets
               |> Array.exists (fun target ->
                   target.Player = plan.Executor
                   && MatchMath.dist target.Position.X target.Position.Y plan.Spot.X plan.Spot.Y > float
                       ctx.Config.Ball.FootReach))

    let private isKeeper (ctx: MatchContext) (side: ClubSide) (player: PlayerId) : bool =
        match MatchWorld.slotOf ctx side player with
        | ValueSome slot -> (MatchWorld.profileOf ctx side slot).Role = SlotRole.Goalkeeper
        | ValueNone -> false

    /// Law 10.3: during kicks from the mark only the taker and the defending goalkeeper stand on the field of play
    /// proper; everyone else waits in the centre circle and the kicking side's goalkeeper on the goal line where it
    /// meets the penalty area boundary. Each side kicks at the goal it attacks, where the law uses one goal for
    /// both, so that goal line is the keeper's own: he is then a short walk from the goal he defends next.
    let private shootoutGathering
        (ctx: MatchContext)
        (side: ClubSide)
        (executor: PlayerId)
        (targets: RestartTarget array)
        : RestartTarget array =
        let layout = ctx.Config.SetPiece.Layout
        let opponents = MatchWorld.oppOf side
        let radius = float layout.ShootoutCircleRadius

        let waiting =
            targets
            |> Array.filter (fun t ->
                t.Player <> executor
                && not (t.Side = opponents && t.Role = RestartRole.Goalkeeper)
                && not (t.Side = side && isKeeper ctx side t.Player))

        // Team-mates alternate around the ring the way players link arms in the circle.
        let ring =
            let own = waiting |> Array.filter (fun t -> t.Side = side)
            let opp = waiting |> Array.filter (fun t -> t.Side = opponents)

            Array.init (max own.Length opp.Length) (fun i ->
                [| if i < own.Length then
                       own.[i]
                   if i < opp.Length then
                       opp.[i] |])
            |> Array.concat

        let seatOf =
            ring
            |> Array.mapi (fun i t ->
                let angle = 2.0 * System.Math.PI * float i / float (max 1 ring.Length)
                t.Player, Vec2.create (radius * cos angle * 1.0<meter>) (radius * sin angle * 1.0<meter>))
            |> dict

        let keeperLine =
            let x, y =
                MatchMath.pitchClamp
                    (float (MatchMath.ownGoalX side))
                    (-(float Pitch.PenaltyAreaHalfWidth + float layout.ShootoutKeeperLineOffset))

            Vec2.create (x * 1.0<meter>) (y * 1.0<meter>)

        // The layout holds every target within a walk of where the player stands; a keeper who has just taken his own
        // kick at the far end must still go back to the middle of his line, however long the walk.
        let defendingLine = Vec2.create (MatchMath.goalX side) 0.0<meter>

        targets
        |> Array.map (fun t ->
            if t.Side = opponents && t.Role = RestartRole.Goalkeeper then
                { t with Position = defendingLine }
            elif t.Side = side && t.Player <> executor && isKeeper ctx side t.Player then
                { t with
                    Role = RestartRole.Support
                    Position = keeperLine
                    Run = ValueNone }
            else
                match seatOf.TryGetValue t.Player with
                | true, position ->
                    { t with
                        Role = RestartRole.Support
                        Position = position
                        Run = ValueNone }
                | _ -> t)

    let plan
        (ctx: MatchContext)
        (world: World)
        (id: RestartId)
        (cause: RestartCause)
        (kind: SetPieceKind)
        (side: ClubSide)
        (x: float<meter>)
        (y: float<meter>)
        (awardTick: int<subtick>)
        : Result<RestartPlan, PlanError> =
        let spot =
            let sx, sy = MatchMath.restartSpot kind side x y
            Vec2.create sx sy

        let taker =
            match cause with
            | RestartCause.ShootoutKick round -> SetPieceTakers.shootoutTaker ctx world side (round - 1)
            | _ -> SetPieceTakers.executor ctx world kind side spot

        match taker with
        | ValueNone -> Error PlanError.NoExecutor
        | ValueSome executorSlot ->
            let executor = (MatchWorld.lineup ctx side).Profiles.[executorSlot].Id

            match SetPieceLayout.plan ctx world id awardTick kind side spot executorSlot with
            | ValueNone -> Error PlanError.NoExecutor
            | ValueSome layout ->
                Ok
                    { Id = id
                      Cause = cause
                      Kind = kind
                      Side = side
                      Spot = spot
                      Executor = executor
                      Targets =
                        match cause with
                        | RestartCause.ShootoutKick _ -> shootoutGathering ctx side executor layout.Marks
                        | _ -> layout.Marks
                      Action = layout.Play
                      AwardTick = awardTick }

module RestartRules =

    type Rule =
        | BallSpot
        | ExecutorActive
        | ExecutorReady
        | OpponentDistance
        | GoalLineException
        | GoalkeeperPosition
        | PenaltyArea
        | KickoffGeometry
        | KickoffHalf
        | ThrowInGeometry
        | TargetReachability
        | BallClearance
        | PenaltyRange
        | PenaltyBehindBall
        | DroppedBallDistance
        | GoalKickArea

    type Violation =
        { Rule: Rule
          Player: PlayerId option
          Detail: string }

    type Validation =
        { Valid: bool
          Violations: Violation list }

    let private violation rule player detail =
        { Rule = rule
          Player = player
          Detail = detail }

    let private clampPoint (x: float) (y: float) : Vec2 =
        let px, py = MatchMath.pitchClamp x y
        Vec2.create (px * 1.0<meter>) (py * 1.0<meter>)

    let private distance (a: Vec2) (b: Vec2) = MatchMath.dist a.X a.Y b.X b.Y

    /// A player on the goal line between the posts: the only place the law allows a free-kick wall or keeper that is
    /// inside the wall distance of the spot.
    let private onGoalLineBetweenPosts (side: ClubSide) (position: Vec2) =
        abs (float position.X - float (MatchMath.goalX side)) < 0.01
        && abs (float position.Y) <= float Pitch.GoalHalfWidth

    let private insidePitch (point: Vec2) =
        abs (float point.X) <= float Pitch.HalfLength
        && abs (float point.Y) <= float Pitch.HalfWidth

    /// Law 15: the thrower may stand on or just beyond the touchline; the layout keeps him within this margin.
    [<Literal>]
    let ThrowInTakerMargin = 1.0

    /// Only the throw-in taker may stand outside the pitch, and only this little way beyond the touchline.
    let private throwInTakerBeyondLine (plan: RestartPlan) (target: RestartTarget) =
        plan.Kind = SetPieceKind.ThrowIn
        && target.Role = RestartRole.Executor
        && abs (float target.Position.X) <= float Pitch.HalfLength
        && abs (float target.Position.Y) <= float Pitch.HalfWidth + ThrowInTakerMargin

    let validate (ctx: MatchContext) (world: World) (plan: RestartPlan) : Validation =
        let errors = ResizeArray<Violation>()
        let spot = plan.Spot
        let side = plan.Side
        let opponents = MatchWorld.oppOf side

        let add rule player detail =
            errors.Add(violation rule player detail)

        let spotLegal =
            match plan.Kind with
            | SetPieceKind.KickOff -> spot.X = 0.0<meter> && spot.Y = 0.0<meter>
            | SetPieceKind.Corner -> abs (abs (float spot.Y) - float Pitch.HalfWidth) < 0.01
            | SetPieceKind.GoalKick ->
                abs (float spot.Y) <= float Pitch.GoalAreaHalfWidth
                && abs (float spot.X - float (MatchMath.ownGoalX side))
                   <= float Pitch.GoalAreaDepth + 0.01
            | SetPieceKind.Penalty ->
                abs (float spot.Y) < 0.01
                && abs (float spot.X - float (MatchMath.goalX side)) = float Pitch.PenaltySpotDistance
            | SetPieceKind.ThrowIn
            | SetPieceKind.FreeKick
            | SetPieceKind.IndirectFreeKick
            | SetPieceKind.DroppedBall -> insidePitch spot

        if not spotLegal then
            add Rule.BallSpot None "restart spot is outside the law-defined area"

        match MatchWorld.slotOf ctx side plan.Executor with
        | ValueNone -> add Rule.ExecutorActive (Some plan.Executor) "executor is not in the lineup"
        | ValueSome slot ->
            let frame = (MatchWorld.team world side).Frame

            if not (MatchWorld.isActive frame slot) then
                add Rule.ExecutorActive (Some plan.Executor) "executor is not active"

            let actual =
                clampPoint (float (MatchWorld.posX frame slot)) (float (MatchWorld.posY frame slot))

            // Ready means the boot reaches the ball, or for a run-up taker that he stands at his mark and walks to the
            // ball after authorization; authorizing from further away only had the strike cancelled.
            let readyAt, readyReach =
                match plan.Targets |> Array.tryFind (fun t -> t.Player = plan.Executor) with
                | Some mark when RestartPlanner.needsRunUp ctx plan ->
                    mark.Position, float ctx.Config.SetPiece.TargetTolerance
                | _ -> spot, float ctx.Config.Ball.FootReach

            if distance actual readyAt > readyReach then
                add Rule.ExecutorReady (Some plan.Executor) "executor is not ready to take the restart"

        // A player sent off or injured after planning has left the pitch; he cannot hold up the restart.
        let onPitch (target: RestartTarget) =
            target.Player = plan.Executor
            || (match MatchWorld.slotIndex ctx target.Side target.Player with
                | -1 -> false
                | slot -> MatchWorld.isActive (MatchWorld.team world target.Side).Frame slot)

        for target in plan.Targets |> Array.filter onPitch do
            if not (insidePitch target.Position || throwInTakerBeyondLine plan target) then
                add Rule.TargetReachability (Some target.Player) "target is outside the pitch"

            let currentPosition =
                match MatchWorld.slotIndex ctx target.Side target.Player with
                | -1 -> ValueNone
                | slot ->
                    let frame = (MatchWorld.team world target.Side).Frame
                    ValueSome(clampPoint (float (MatchWorld.posX frame slot)) (float (MatchWorld.posY frame slot)))

            match currentPosition with
            | ValueSome current ->
                if distance current target.Position > float ctx.Config.SetPiece.MaxTargetDistance then
                    add Rule.TargetReachability (Some target.Player) "target is unreachable"

                // A throw-in leaves the hands, so no body near the line can touch it before release.
                if
                    target.Player <> plan.Executor
                    && plan.Kind <> SetPieceKind.ThrowIn
                    && distance current spot < float ctx.Config.SetPiece.BallClearance
                                               - float ctx.Config.SetPiece.TargetTolerance
                then
                    add Rule.BallClearance (Some target.Player) "player is still at the ball"
            | ValueNone -> add Rule.TargetReachability (Some target.Player) "target player is not in the lineup"

            if target.Side = opponents then
                match plan.Kind, target.Role with
                | SetPieceKind.Corner, _ ->
                    let required = float ctx.Config.SetPiece.WallDistance
                    let tolerance = float ctx.Config.SetPiece.TargetTolerance
                    let targetDistance = distance target.Position spot

                    let currentDistance =
                        match currentPosition with
                        | ValueSome current -> distance current spot
                        | ValueNone -> required

                    if targetDistance + tolerance < required then
                        add Rule.OpponentDistance (Some target.Player) "corner target is inside the minimum distance"

                    if currentDistance + tolerance < required then
                        add
                            Rule.OpponentDistance
                            (Some target.Player)
                            "opponent has not yet vacated the corner distance"
                | (SetPieceKind.FreeKick | SetPieceKind.IndirectFreeKick), RestartRole.Wall ->
                    // Law 13.2: a spot this close to the goal line puts the wall on that line, between the posts.
                    if SetPieceLayout.goalLineWall ctx.Config.SetPiece.WallDistance side spot then
                        if not (onGoalLineBetweenPosts side target.Position) then
                            add
                                Rule.GoalLineException
                                (Some target.Player)
                                "wall is off the goal line between the posts"
                    else
                        let d = distance target.Position spot

                        if d + float ctx.Config.SetPiece.TargetTolerance < float ctx.Config.SetPiece.WallDistance then
                            add Rule.OpponentDistance (Some target.Player) "wall is inside the minimum distance"
                | (SetPieceKind.FreeKick | SetPieceKind.IndirectFreeKick), RestartRole.Goalkeeper ->
                    // The goal line is the exception to the distance, not a place a keeper is bound to: he may stand
                    // anywhere the other opponents may.
                    let d = distance target.Position spot

                    if
                        d + float ctx.Config.SetPiece.TargetTolerance < float ctx.Config.SetPiece.WallDistance
                        && not (onGoalLineBetweenPosts side target.Position)
                    then
                        add
                            Rule.GoalLineException
                            (Some target.Player)
                            "goalkeeper is inside the minimum distance and off the goal line"
                | SetPieceKind.Penalty, RestartRole.Goalkeeper ->
                    if
                        abs (float target.Position.X - float (MatchMath.goalX side)) > 0.01
                        || abs (float target.Position.Y) > 0.01
                    then
                        add
                            Rule.GoalkeeperPosition
                            (Some target.Player)
                            "penalty goalkeeper must remain on the goal line"
                | SetPieceKind.GoalKick, _ when Pitch.isInPenaltyArea opponents target.Position.X target.Position.Y ->
                    add Rule.GoalKickArea (Some target.Player) "opponent is inside the kicking team's penalty area"
                | _ -> ()

        if plan.Kind = SetPieceKind.KickOff then
            let tolerance = float ctx.Config.SetPiece.TargetTolerance

            for target in plan.Targets |> Array.filter onPitch do
                if
                    target.Side = opponents
                    && MatchMath.dist target.Position.X target.Position.Y 0.0<meter> 0.0<meter> < 9.15
                then
                    add Rule.KickoffGeometry (Some target.Player) "opponent is inside the centre circle"

                // Law 8.1: the halfway line is the boundary, the executor on the spot may stand on it.
                if float target.Position.X * MatchMath.goalDirection target.Side > tolerance then
                    add Rule.KickoffHalf (Some target.Player) "player is in the opponents' half at kick-off"

        if plan.Kind = SetPieceKind.Penalty then
            let tolerance = float ctx.Config.SetPiece.TargetTolerance
            let spotX = float spot.X

            for target in plan.Targets |> Array.filter onPitch do
                // Only the taker and the defending goalkeeper may stand in the area or on the line.
                let exempt =
                    target.Player = plan.Executor
                    || (target.Side = opponents && target.Role = RestartRole.Goalkeeper)

                if not exempt then
                    if Pitch.isInPenaltyArea side target.Position.X target.Position.Y then
                        add Rule.PenaltyArea (Some target.Player) "player is inside the penalty area"

                    if distance target.Position spot + tolerance < float ctx.Config.SetPiece.WallDistance then
                        add
                            Rule.PenaltyRange
                            (Some target.Player)
                            "player is inside the minimum distance of the penalty spot"

                    // Depth from the goal the kick is taken towards: the ball's own depth is the reference.
                    let depth =
                        (float (MatchMath.goalX side) - float target.Position.X)
                        * MatchMath.goalDirection side

                    let ballDepth =
                        (float (MatchMath.goalX side) - spotX) * MatchMath.goalDirection side

                    if depth + tolerance < ballDepth then
                        add Rule.PenaltyBehindBall (Some target.Player) "player is nearer the goal line than the ball"

        if plan.Kind = SetPieceKind.DroppedBall then
            for target in plan.Targets |> Array.filter onPitch do
                if
                    target.Player <> plan.Executor
                    && distance target.Position spot + float ctx.Config.SetPiece.TargetTolerance < float
                        ctx.Config.SetPiece.DroppedBallDistance
                then
                    add Rule.DroppedBallDistance (Some target.Player) "player is inside the dropped-ball distance"

        if plan.Kind = SetPieceKind.ThrowIn then
            match plan.Action with
            | RestartAction.RestartPass receiver ->
                match plan.Targets |> Array.tryFind (fun t -> t.Player = receiver) with
                | Some target when abs (float target.Position.Y) >= float Pitch.HalfWidth ->
                    add Rule.ThrowInGeometry (Some receiver) "throw-in receiver target is on the touchline"
                | None -> add Rule.ThrowInGeometry (Some receiver) "throw-in receiver is not planned"
                | _ -> ()
            | _ -> add Rule.ThrowInGeometry None "throw-in has no legal receiver action"

        { Valid = errors.Count = 0
          Violations = if errors.Count = 0 then [] else List.ofSeq errors }
