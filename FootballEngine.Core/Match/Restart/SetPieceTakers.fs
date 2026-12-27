namespace FootballEngine.Core.Match

open FootballEngine.Domain
open FootballEngine.Core.Match

/// Who strikes a restart. Each kind has one rule, chosen from the players on the pitch when the restart is planned;
/// ties fall to the lowest slot so the same world always names the same taker.
module SetPieceTakers =

    let private isOutfield (ctx: MatchContext) (side: ClubSide) (slot: int) =
        (MatchWorld.profileOf ctx side slot).Role <> SlotRole.Goalkeeper

    let private activeSlots (world: World) (side: ClubSide) : int array =
        MatchWorld.activeSlots (MatchWorld.team world side).Frame |> Array.sort

    /// A taker who cannot reach the spot in the restart's time would hold the restart forever, so only players
    /// within that reach are candidates. A side with nobody in reach falls back to its whole squad.
    let private inReach (ctx: MatchContext) (world: World) (side: ClubSide) (spot: Vec2) (slots: int array) =
        let frame = (MatchWorld.team world side).Frame

        let limit =
            float ctx.Config.SetPiece.MaxTargetDistance
            - float ctx.Config.SetPiece.TargetTolerance

        let near =
            slots
            |> Array.filter (fun slot ->
                MatchMath.dist spot.X spot.Y (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)
                <= limit)

        if near.Length > 0 then near else slots

    /// The goalkeeper on the pitch, found by his lineup role: TeamWorld.GoalkeeperSlot is never assigned by the
    /// engine, so it cannot name him.
    let private keeperOf (ctx: MatchContext) (world: World) (side: ClubSide) : int voption =
        activeSlots world side
        |> Array.tryFind (fun slot -> (MatchWorld.profileOf ctx side slot).Role = SlotRole.Goalkeeper)
        |> ValueOption.ofOption

    let private outfielders (ctx: MatchContext) (world: World) (side: ClubSide) (spot: Vec2) : int array =
        activeSlots world side
        |> Array.filter (isOutfield ctx side)
        |> inReach ctx world side spot

    /// The highest key wins; equal keys keep the earlier slot, which the sorted input guarantees is the lower one.
    let private bestBy (key: int -> float * float) (slots: int array) : int voption =
        slots
        |> Array.fold
            (fun (best: struct (int * (float * float)) voption) slot ->
                let k = key slot

                match best with
                | ValueNone -> ValueSome(struct (slot, k))
                | ValueSome(struct (_, bestKey)) when k > bestKey -> ValueSome(struct (slot, k))
                | ValueSome _ -> best)
            ValueNone
        |> ValueOption.map (fun (struct (slot, _)) -> slot)

    let private nearestTo (world: World) (side: ClubSide) (spot: Vec2) (slots: int array) : int voption =
        let frame = (MatchWorld.team world side).Frame

        bestBy
            (fun slot ->
                let d =
                    MatchMath.dist spot.X spot.Y (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)

                -d, 0.0)
            slots

    let private rolePreference (role: SlotRole) =
        match role with
        | SlotRole.Striker -> 2.0
        | SlotRole.AttackingMid -> 1.0
        | _ -> 0.0

    /// The foot that bends the ball in from a corner. Attackers face their goal, so y grows to their left:
    /// a corner at negative y is on the attacker's right, and a left foot there curls back towards the goal.
    let private inswingerFoot (side: ClubSide) (spotY: float<meter>) : ContactFoot =
        if float spotY * MatchMath.goalDirection side < 0.0 then
            ContactFoot.Left
        else
            ContactFoot.Right

    /// How a free kick is restarted. It is read from the kind and the spot alone, so the taker and the layout that
    /// follows always agree on the play.
    type FreeKickPlay =
        | Direct
        | Crossed
        | Short

    let freeKickPlay
        (ctx: MatchContext)
        (routine: AttackingRoutine)
        (side: ClubSide)
        (kind: SetPieceKind)
        (spot: Vec2)
        : FreeKickPlay =
        let cfg = ctx.Config.SetPiece
        let range = MatchMath.distanceToGoal side spot.X spot.Y
        let lateral = abs (float spot.Y)

        let depth =
            (float (MatchMath.goalX side) - float spot.X) * MatchMath.goalDirection side

        if
            kind = SetPieceKind.FreeKick
            && range <= float cfg.DirectFreeKickRange
            && lateral <= float cfg.DirectFreeKickLateral
        then
            Direct
        elif
            (depth <= float cfg.CrossedFreeKickMaxDepth
             && lateral >= float cfg.CrossedFreeKickMinLateral)
            || (kind = SetPieceKind.IndirectFreeKick && range <= float cfg.IndirectCrossRange)
        then
            // Only a kick that would be crossed has a delivery for the manager to choose.
            if routine = AttackingRoutine.Short then Short else Crossed
        else
            Short

    /// The player who shoots a free kick from range; a free kick struck at goal uses this instead of the default.
    let directFreeKickTaker (ctx: MatchContext) (world: World) (side: ClubSide) (spot: Vec2) : int voption =
        let weights = ctx.Config.SetPiece.Takers

        outfielders ctx world side spot
        |> bestBy (fun slot ->
            let p = MatchWorld.profileOf ctx side slot

            let score =
                float p.FreeKick * weights.DirectFreeKickTechniqueWeight
                + float p.LongShots * weights.DirectFreeKickLongShotsWeight

            score, 0.0)

    /// The best crosser: a corner and a crossed free kick are both deliveries into the box.
    let private crossingTaker (ctx: MatchContext) (world: World) (side: ClubSide) (spot: Vec2) : int voption =
        let weights = ctx.Config.SetPiece.Takers
        let footWanted = inswingerFoot side spot.Y

        outfielders ctx world side spot
        |> bestBy (fun slot ->
            let p = MatchWorld.profileOf ctx side slot

            let score =
                float p.Crossing * weights.CornerCrossingWeight
                + float p.FreeKick * weights.CornerFreeKickWeight

            // The foot only breaks a tie in the blended score, so it never overrides a clearly better crosser.
            let footMatch = if p.Morphology.PreferredFoot = footWanted then 1.0 else 0.0
            score, footMatch)

    let private penaltyScore (ctx: MatchContext) (side: ClubSide) (slot: int) : float =
        let weights = ctx.Config.SetPiece.Takers
        let p = MatchWorld.profileOf ctx side slot

        float p.Penalty * weights.PenaltyTakingWeight
        + float p.Composure * weights.PenaltyComposureWeight
        + float p.Finishing * weights.PenaltyFinishingWeight

    /// Law 10.3: a side's kicking order is fixed before the first kick; the best takers go first and the goalkeeper last.
    let shootoutOrder (ctx: MatchContext) (world: World) (side: ClubSide) : int array =
        MatchWorld.activeSlots (MatchWorld.team world side).Frame
        |> Array.sortBy (fun slot ->
            let keeper = (MatchWorld.profileOf ctx side slot).Role = SlotRole.Goalkeeper
            (if keeper then 1 else 0), -(penaltyScore ctx side slot), slot)

    /// Both sides kick with equal numbers (Law 10.3), so the larger side's last-ranked players never kick, and nobody
    /// kicks a second time before every eligible team-mate has kicked once.
    let shootoutTaker (ctx: MatchContext) (world: World) (side: ClubSide) (kicks: int) : int voption =
        let own = shootoutOrder ctx world side
        let opp = shootoutOrder ctx world (MatchWorld.oppOf side)
        let eligible = min own.Length opp.Length

        if eligible = 0 then
            ValueNone
        else
            ValueSome own.[kicks % eligible]

    let executor (ctx: MatchContext) (world: World) (kind: SetPieceKind) (side: ClubSide) (spot: Vec2) : int voption =
        let weights = ctx.Config.SetPiece.Takers
        let frame = (MatchWorld.team world side).Frame

        match kind with
        | SetPieceKind.Penalty ->
            outfielders ctx world side spot
            |> bestBy (fun slot -> penaltyScore ctx side slot, 0.0)

        | SetPieceKind.Corner -> crossingTaker ctx world side spot

        | SetPieceKind.ThrowIn ->
            let flankReach = float weights.ThrowInFlankReach

            let sameSide =
                outfielders ctx world side spot
                |> Array.filter (fun slot ->
                    let role = (MatchWorld.profileOf ctx side slot).Role
                    let onTheFlank = role = SlotRole.FullBack || role = SlotRole.Winger

                    onTheFlank
                    && float (MatchWorld.posY frame slot) * float spot.Y > 0.0
                    && MatchMath.dist spot.X spot.Y (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)
                       <= flankReach)

            match nearestTo world side spot sameSide with
            | ValueSome slot -> ValueSome slot
            | ValueNone -> nearestTo world side spot (outfielders ctx world side spot)

        | SetPieceKind.GoalKick ->
            match keeperOf ctx world side with
            | ValueSome slot -> ValueSome slot
            | ValueNone -> nearestTo world side spot (inReach ctx world side spot (activeSlots world side))

        | SetPieceKind.KickOff ->
            outfielders ctx world side spot
            |> bestBy (fun slot ->
                let p = MatchWorld.profileOf ctx side slot

                let d =
                    MatchMath.dist 0.0<meter> 0.0<meter> (MatchWorld.posX frame slot) (MatchWorld.posY frame slot)

                rolePreference p.Role, -d)

        | SetPieceKind.DroppedBall ->
            let ownArea = Pitch.isInPenaltyArea (MatchWorld.oppOf side) spot.X spot.Y

            match keeperOf ctx world side with
            | ValueSome slot when ownArea -> ValueSome slot
            | _ -> nearestTo world side spot (inReach ctx world side spot (activeSlots world side))

        | SetPieceKind.FreeKick
        | SetPieceKind.IndirectFreeKick ->
            match freeKickPlay ctx (MatchWorld.team world side).Tactics.SetPieceAttack side kind spot with
            | Direct -> directFreeKickTaker ctx world side spot
            | Crossed -> crossingTaker ctx world side spot
            | Short -> nearestTo world side spot (outfielders ctx world side spot)
