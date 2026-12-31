namespace FootballEngine.Core.Match

open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match

/// Where every participant stands for a restart, and the play that follows. Pure: it reads the world and the
/// configuration and returns targets; the planner publishes them and RestartRules checks the laws they must meet.
module SetPieceLayout =

    type Layout =
        { Marks: RestartTarget array
          Play: RestartAction }

    /// Law 8.1: the centre circle is 9.15 m; opponents of a kick-off stay outside it.
    [<Literal>]
    let CentreCircleRadius = 9.15

    /// Law 15: opponents stand at least 2 m from where the throw-in is taken.
    [<Literal>]
    let ThrowInOpponentDistance = 2.0

    let clampPoint (x: float) (y: float) : Vec2 =
        let px, py = MatchMath.pitchClamp x y
        Vec2.create (px * 1.0<meter>) (py * 1.0<meter>)

    let distance (a: Vec2) (b: Vec2) = MatchMath.dist a.X a.Y b.X b.Y

    /// Deterministic organic jitter in [-radius, +radius] per axis from restart id and player id, applied before
    /// every legal guard so players cluster like humans instead of standing on a ruler-straight grid.
    let private jitterOf (id: RestartId) (PlayerId pid) (salt: uint64) (radius: float) : struct (float * float) =
        if radius <= 0.0 then
            struct (0.0, 0.0)
        else
            let (RestartId raw) = id

            let mix s =
                let mutable z =
                    raw
                    ^^^ (uint64 (uint32 pid) * 0x9E3779B97F4A7C15UL)
                    ^^^ (s * 0xC2B2AE3D27D4EB4FUL)

                z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
                z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
                let u = float ((z ^^^ (z >>> 31)) >>> 11) / 9007199254740992.0
                (u * 2.0 - 1.0) * radius

            struct (mix salt, mix (salt + 1UL))

    let private jitterPoint (id: RestartId) (player: PlayerId) (salt: uint64) (rx: float) (ry: float) (p: Vec2) : Vec2 =
        let struct (jx, _) = jitterOf id player salt rx
        let struct (_, jy) = jitterOf id player (salt + 7UL) ry
        clampPoint (float p.X + jx) (float p.Y + jy)

    /// Pushes a point radially from the spot to the required distance. A touchline clip can put the result back
    /// inside the circle, so the fallback is the nearest of four cardinal points that is still outside it.
    let awayFrom (spot: Vec2) (point: Vec2) (required: float) : Vec2 =
        let dx = float point.X - float spot.X
        let dy = float point.Y - float spot.Y
        let d = sqrt (dx * dx + dy * dy)

        let projected =
            if d >= required then
                point
            elif d < 0.001 then
                clampPoint (float spot.X + required) (float spot.Y)
            else
                clampPoint (float spot.X + dx / d * required) (float spot.Y + dy / d * required)

        // The radial projection lands exactly on the circle; rounding can leave it a hair inside, which used to
        // send a penalty defender to a fallback point inside the area and freeze the kick.
        if distance spot projected >= required - 1e-6 then
            projected
        else
            [| clampPoint (float spot.X + required) (float spot.Y)
               clampPoint (float spot.X - required) (float spot.Y)
               clampPoint (float spot.X) (float spot.Y + required)
               clampPoint (float spot.X) (float spot.Y - required) |]
            |> Array.minBy (fun candidate -> -(min required (distance spot candidate)), distance point candidate)

    /// The nearest place to `point` an opponent of the restart may stand until the ball is in play: 9.15 m from a
    /// free kick or corner, and 2 m from a throw-in on a mark kept off the touchline (Laws 13, 15, 17). Planned marks
    /// and the points markers follow after authorization both pass through it, so neither leads a man inside.
    let opponentMark (cfg: SetPieceConfig) (kind: SetPieceKind) (spot: Vec2) (point: Vec2) : Vec2 =
        match kind with
        | SetPieceKind.Corner
        | SetPieceKind.FreeKick
        | SetPieceKind.IndirectFreeKick -> awayFrom spot point (float cfg.WallDistance + float cfg.TargetTolerance)
        | SetPieceKind.ThrowIn ->
            let limit = float Pitch.HalfWidth - float cfg.Layout.ThrowInOpponentInset

            let inside =
                clampPoint (float point.X) (MatchMath.clamp -limit limit (float point.Y))

            awayFrom spot inside (ThrowInOpponentDistance + float cfg.TargetTolerance)
        | _ -> point

    /// A player on the pitch when the restart is planned. Field names are prefixed so they never shadow the fields
    /// of the restart targets built from them.
    type private Seat =
        { SeatIndex: int
          SeatSide: ClubSide
          SeatSlot: int
          SeatPlayer: PlayerId
          SeatProfile: PlayerProfile
          SeatPos: Vec2 }

    let private seatsOf (ctx: MatchContext) (world: World) (side: ClubSide) (offset: int) : Seat array =
        let frame = (MatchWorld.team world side).Frame

        MatchWorld.activeSlots frame
        |> Array.sort
        |> Array.mapi (fun i slot ->
            let profile = MatchWorld.profileOf ctx side slot

            { SeatIndex = offset + i
              SeatSide = side
              SeatSlot = slot
              SeatPlayer = profile.Id
              SeatProfile = profile
              SeatPos = clampPoint (float (MatchWorld.posX frame slot)) (float (MatchWorld.posY frame slot)) })

    /// Own side first, then the opponents; a seat's index is its position in this array.
    let private allSeats (ctx: MatchContext) (world: World) (side: ClubSide) : Seat array =
        let own = seatsOf ctx world side 0
        let opp = seatsOf ctx world (MatchWorld.oppOf side) own.Length
        Array.append own opp

    let private ofSide (side: ClubSide) (seats: Seat array) =
        seats |> Array.filter (fun s -> s.SeatSide = side)

    let private outfield (seats: Seat array) =
        seats |> Array.filter (fun s -> s.SeatProfile.Role <> SlotRole.Goalkeeper)

    let private free (marks: RestartTarget voption array) (seats: Seat array) =
        seats |> Array.filter (fun s -> ValueOption.isNone marks.[s.SeatIndex])

    let private byDistance (point: Vec2) (seats: Seat array) : Seat array =
        seats |> Array.sortBy (fun s -> distance point s.SeatPos, s.SeatIndex)

    let private target (seat: Seat) (role: RestartRole) (position: Vec2) (run: Vec2 voption) : RestartTarget =
        { Side = seat.SeatSide
          Player = seat.SeatPlayer
          Role = role
          Position = position
          Run = run }

    let private put (marks: RestartTarget voption array) (seat: Seat) (t: RestartTarget) =
        marks.[seat.SeatIndex] <- ValueSome t

    /// A player cannot be sent further than the rules let a restart ask of him: the target is cut back along the
    /// line from where he stands, which keeps the point on the same side of the spot as the layout intended.
    let private reachable (limit: float) (seat: Seat) (point: Vec2) : Vec2 =
        let dist = distance seat.SeatPos point

        if dist <= limit then
            point
        else
            let f = limit / dist

            clampPoint
                (float seat.SeatPos.X + (float point.X - float seat.SeatPos.X) * f)
                (float seat.SeatPos.Y + (float point.Y - float seat.SeatPos.Y) * f)

    /// Players without a place keep their ground, pushed off the spot by the clearance. Every target is then held
    /// within reach, since an unreachable target keeps the restart from ever being authorized. The law's guard runs
    /// last: cutting a far target back toward its player can bring it inside the opponents' distance, and an
    /// opponent standing on such a mark held the restart until the referee gave up waiting.
    let private finish
        (seats: Seat array)
        (marks: RestartTarget voption array)
        (spot: Vec2)
        (clearance: float)
        (reach: float)
        (guard: Seat -> RestartTarget -> Vec2)
        (play: RestartAction)
        : Layout =
        { Marks =
            seats
            |> Array.map (fun seat ->
                let t =
                    match marks.[seat.SeatIndex] with
                    | ValueSome t -> t
                    | ValueNone -> target seat RestartRole.Support (awayFrom spot seat.SeatPos clearance) ValueNone

                // The executor's mark is the ball: shortened toward where he stood, it was a spot from which he
                // could never take the kick, and the restart waited for him forever.
                let reached =
                    if t.Role = RestartRole.Executor then
                        t
                    else
                        { t with
                            Position = reachable reach seat t.Position }

                { reached with
                    Position = guard seat reached })
          Play = play }

    /// Pressure is read from current positions: that is what a player can react to before the kick is taken.
    let private countWithin (opponents: Seat array) (point: Vec2) (radius: float) =
        opponents
        |> Array.filter (fun s -> distance point s.SeatPos <= radius)
        |> Array.length

    /// Interleaves two ordered groups so each attacker on the arc has a defender beside him for the rebound.
    let private interleave (a: Seat array) (b: Seat array) : Seat array =
        [| for i in 0 .. (max a.Length b.Length) - 1 do
               if i < a.Length then
                   yield a.[i]

               if i < b.Length then
                   yield b.[i] |]

    // ---- Throw-in ----

    /// The three options a thrower has, in the order that breaks ties between equally pressed ones:
    /// infield, back to the thrower, and a run down the line.
    let private throwInOptions (cfg: SetPieceLayoutConfig) (side: ClubSide) (spot: Vec2) : Vec2 array =
        let d = MatchMath.goalDirection side
        let sx = float spot.X
        let sy = MatchMath.signOf (float spot.Y)
        let halfWidth = float Pitch.HalfWidth

        [| clampPoint (sx + float cfg.ThrowInInfieldAhead * d) (sy * (halfWidth - float cfg.ThrowInInfieldInset))
           clampPoint (sx - float cfg.ThrowInBackBehind * d) (sy * (halfWidth - float cfg.ThrowInBackInset))
           clampPoint (sx + float cfg.ThrowInDownLineAhead * d) (sy * (halfWidth - float cfg.ThrowInDownLineInset)) |]

    /// The point `depth` metres from `from` along the line toward `towards`, kept on the pitch.
    let private towardPoint (from: Vec2) (towards: Vec2) (depth: float) : Vec2 =
        let dx = float towards.X - float from.X
        let dy = float towards.Y - float from.Y
        let len = sqrt (dx * dx + dy * dy)

        if len < 1e-6 then
            from
        else
            clampPoint (float from.X + dx / len * depth) (float from.Y + dy / len * depth)

    /// The point a marker takes: a stride between his man and the goal that the marked opponent defends.
    let private goalSidePoint (mark: Vec2) (goal: float<meter>) (depth: float) : Vec2 =
        let dx = float goal - float mark.X
        let dy = -(float mark.Y)
        let len = sqrt (dx * dx + dy * dy)

        if len < 1e-6 then
            mark
        else
            clampPoint (float mark.X + dx / len * depth) (float mark.Y + dy / len * depth)

    let private throwIn
        (ctx: MatchContext)
        (id: RestartId)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece.Layout
        let halfWidth = float Pitch.HalfWidth
        let sy = MatchMath.signOf (float spot.Y)
        let goal = MatchMath.goalX side

        // The thrower's feet may touch the line; the planner accepts him at most a metre beyond it.
        let takerY = sy * (halfWidth + float cfg.ThrowInTakerBeyondLine)
        put marks taker (target taker RestartRole.Executor (Vec2.create spot.X (takerY * 1.0<meter>)) ValueNone)

        let receivers =
            ofSide side seats
            |> Array.filter (fun s -> s.SeatIndex <> taker.SeatIndex && s.SeatProfile.Role <> SlotRole.Goalkeeper)
            |> byDistance spot
            |> Array.truncate 3

        let options = throwInOptions cfg side spot
        let optionOf = Array.create receivers.Length (-1)
        let optionTaken = Array.create options.Length false

        // Greedy: the closest free receiver-option pair is fixed first, which keeps the total walk short.
        for _ in 1 .. receivers.Length do
            let mutable bestR = -1
            let mutable bestO = -1
            let mutable bestD = System.Double.MaxValue

            for r in 0 .. receivers.Length - 1 do
                if optionOf.[r] < 0 then
                    for o in 0 .. options.Length - 1 do
                        if not optionTaken.[o] then
                            let walk = distance receivers.[r].SeatPos options.[o]

                            if walk < bestD then
                                bestR <- r
                                bestO <- o
                                bestD <- walk

            optionOf.[bestR] <- bestO
            optionTaken.[bestO] <- true

        // A receiver who must run past ThrowInMaxOptionWalk to his option is not a short option: the restart would
        // wait for him. When nobody can reach an option the nearest three keep their options, as before.
        let reachable =
            [| for r in 0 .. receivers.Length - 1 do
                   if
                       distance receivers.[r].SeatPos options.[optionOf.[r]]
                       <= float cfg.ThrowInMaxOptionWalk
                   then
                       yield r |]

        let chosen =
            if reachable.Length = 0 then
                [| 0 .. receivers.Length - 1 |]
            else
                reachable

        let receivers = chosen |> Array.map (fun r -> receivers.[r])
        let optionOf = chosen |> Array.map (fun r -> optionOf.[r])

        if receivers.Length = 0 then
            RestartAction.RestartClearance(spot.X + 15.0<meter> * MatchMath.goalDirection side, spot.Y)
        else
            let opponents = outfield (ofSide (MatchWorld.oppOf side) seats)

            let pressure (point: Vec2) =
                countWithin opponents point (float cfg.ThrowInPressureRadius)

            let passRank =
                [| 0 .. receivers.Length - 1 |]
                |> Array.minBy (fun r -> pressure options.[optionOf.[r]], optionOf.[r])

            let receiverMarks = Array.zeroCreate<Vec2> receivers.Length

            for r in 0 .. receivers.Length - 1 do
                let role =
                    if r = passRank then
                        RestartRole.Receiver
                    else
                        RestartRole.ShortOption

                let j = float ctx.Config.SetPiece.LayoutOrganicJitter * 0.75

                let markPos =
                    jitterPoint id receivers.[r].SeatPlayer 11UL j j options.[optionOf.[r]]

                receiverMarks.[r] <- markPos

                // Primary receiver checks toward the thrower; secondary option peels dynamically down-line or infield
                // so throw-in receivers create genuine off-ball movement instead of standing frozen as decoys.
                let run =
                    if r = passRank then
                        ValueSome(towardPoint markPos spot (float cfg.ThrowInCheckRunDistance))
                    else
                        let d = MatchMath.goalDirection side

                        let peel =
                            clampPoint
                                (float markPos.X + (if r % 2 = 0 then 2.4 else -1.8) * d)
                                (float markPos.Y - sy * 1.4)

                        ValueSome peel

                put marks receivers.[r] (target receivers.[r] role markPos run)

            for r in 0 .. receivers.Length - 1 do
                let mark = receiverMarks.[r]
                let marker = opponents |> free marks |> byDistance mark |> Array.tryHead

                match marker with
                | Some m ->
                    let point = goalSidePoint mark goal (float cfg.ThrowInMarkerDistance)
                    put marks m (target m (RestartRole.Marker receivers.[r].SeatPlayer) point ValueNone)
                | None -> ()

            RestartAction.RestartPass receivers.[passRank].SeatPlayer

    // ---- Kick-off ----

    /// Law 8.1: an own-half point over the halfway line moves to the nearest legal place on its radius.
    let private intoOwnHalf (dir: float) (radius: float) (point: Vec2) : Vec2 =
        if float point.X * dir <= 0.0 then
            point
        else
            clampPoint (-dir * radius) (float point.Y)

    let private kickOff
        (ctx: MatchContext)
        (id: RestartId)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let layout = cfg.Layout
        let d = MatchMath.goalDirection side
        let jitter = float cfg.LayoutOrganicJitter
        // An opponent counts as set a stride short of his mark, so the mark sits that far outside the circle.
        let circle = CentreCircleRadius + float cfg.SettleTolerance

        // Place the kickoff taker 0.75 m on his own side of the spot so he stands strictly in his own half facing play.
        let takerSpot = clampPoint (-0.75 * d) 0.0
        put marks taker (target taker RestartRole.Executor takerSpot ValueNone)

        let candidates =
            ofSide side seats
            |> Array.filter (fun s -> s.SeatIndex <> taker.SeatIndex && s.SeatProfile.Role <> SlotRole.Goalkeeper)

        let centrals =
            candidates
            |> Array.filter (fun s ->
                s.SeatProfile.Role = SlotRole.CenterMid
                || s.SeatProfile.Role = SlotRole.DefensiveMid)

        let pool = if centrals.Length > 0 then centrals else candidates

        // The most central midfielder takes the backward pass, so the restart stays on his own side of the halfway line.
        let receiver =
            pool
            |> Array.sortBy (fun s -> abs (float s.SeatPos.Y), s.SeatIndex)
            |> Array.tryHead

        let receiverPoint =
            let basePt = clampPoint (-(float layout.KickOffReceiverDepth) * d) 0.0

            match receiver with
            | Some r ->
                let jPt = jitterPoint id r.SeatPlayer 19UL (jitter * 0.5) (jitter * 0.8) basePt
                intoOwnHalf d (float cfg.BallClearance) (awayFrom spot jPt (float cfg.BallClearance))
            | None -> basePt

        match receiver with
        | Some r -> put marks r (target r RestartRole.Receiver receiverPoint ValueNone)
        | None -> ()

        for seat in seats do
            if ValueOption.isNone marks.[seat.SeatIndex] then
                let jPos =
                    if seat.SeatProfile.Role = SlotRole.Goalkeeper then
                        seat.SeatPos
                    else
                        jitterPoint id seat.SeatPlayer 23UL jitter jitter seat.SeatPos

                let position =
                    if seat.SeatSide = side then
                        // The margin keeps own players off the line after rounding; the radius keeps them off the ball.
                        let margin = float layout.KickOffHalfMargin

                        let x =
                            if float jPos.X * d > -margin then
                                -margin * d
                            else
                                float jPos.X

                        let pushed = awayFrom spot (clampPoint x (float jPos.Y)) (float cfg.BallClearance)

                        intoOwnHalf d (float cfg.BallClearance) pushed
                    else
                        // Opponents stay outside the centre circle and, by the same margin as the kicking side, off
                        // the halfway line: a mark inside the arrival tolerance of the line can still be over it.
                        let oppDir = MatchMath.goalDirection seat.SeatSide
                        let margin = float layout.KickOffHalfMargin

                        let x =
                            if float jPos.X * oppDir > -margin then
                                -margin * oppDir
                            else
                                float jPos.X

                        let pushed = awayFrom spot (clampPoint x (float jPos.Y)) circle
                        intoOwnHalf oppDir circle pushed

                put marks seat (target seat RestartRole.Support position ValueNone)

        match receiver with
        | Some r -> RestartAction.RestartPass r.SeatPlayer
        | None -> RestartAction.RestartClearance(spot.X + 15.0<meter> * d, spot.Y)

    // ---- Goal kick ----

    /// Law 16.1: an opponent inside the kicking team's area leaves by the nearer exit: the area's edge or its side.
    let private exitKickerArea (ctx: MatchContext) (kicker: ClubSide) (point: Vec2) : Vec2 =
        let ownX = float (MatchMath.ownGoalX kicker)
        let dir = MatchMath.goalDirection kicker
        let depth = (float point.X - ownX) * dir
        let tolerance = float ctx.Config.SetPiece.TargetTolerance

        if
            depth < float Pitch.PenaltyAreaDepth
            && abs (float point.Y) <= float Pitch.PenaltyAreaHalfWidth
        then
            let byDepth =
                clampPoint (ownX + dir * (float Pitch.PenaltyAreaDepth + tolerance)) (float point.Y)

            let byWidth =
                clampPoint
                    (float point.X)
                    (MatchMath.signOf (float point.Y)
                     * (float Pitch.PenaltyAreaHalfWidth + tolerance))

            if distance point byDepth <= distance point byWidth then
                byDepth
            else
                byWidth
        else
            point

    let private goalKick
        (ctx: MatchContext)
        (awardTick: int<subtick>)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let layout = cfg.Layout
        let d = MatchMath.goalDirection side
        let o = float (MatchMath.ownGoalX side)
        let ownGoal = clampPoint o 0.0
        let opponents = outfield (ofSide (MatchWorld.oppOf side) seats)

        // Two centre backs, ordered by y so the one on the left of the field takes the negative mark.
        let centreBacks =
            ofSide side seats
            |> Array.filter (fun s -> s.SeatIndex <> taker.SeatIndex && s.SeatProfile.Role = SlotRole.Defender)
            |> byDistance ownGoal
            |> Array.truncate 2
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        let cbWidth = float layout.GoalKickCentreBackWidth

        let cbWidthFor (i: int) (seat: Seat) =
            match centreBacks.Length with
            | 2 -> if i = 0 then -cbWidth else cbWidth
            | _ -> if float seat.SeatPos.Y < 0.0 then -cbWidth else cbWidth

        let cbMarks =
            centreBacks
            |> Array.mapi (fun i s -> clampPoint (o + float layout.GoalKickCentreBackDepth * d) (cbWidthFor i s))

        // The centre back with less pressure on him takes the short pass, if the pressure allows one.
        let pressures =
            cbMarks
            |> Array.map (fun point -> countWithin opponents point (float layout.GoalKickShortRadius))

        let club = if side = ClubSide.Home then ctx.HomeClub else ctx.AwayClub

        // How often a side goes long is its style; which kick it is varies by a hash of the award, because a
        // restart plan is laid out without drawing randomness and must come out the same on every replay.
        let goesLong =
            let share =
                layout.GoalKickLongShare
                + (float club.BaseTactics.Directness - 0.5) * layout.GoalKickLongShareDirectness
                |> MatchMath.clamp01

            let h =
                (uint64 (int awardTick) * 0x9E3779B97F4A7C15UL)
                ^^^ (if side = ClubSide.Home then 0x2545F4914F6CDD1DUL else 0UL)

            let h = (h ^^^ (h >>> 31)) * 0x94D049BB133111EBUL
            float ((h ^^^ (h >>> 29)) >>> 11) / 9007199254740992.0 < share

        let shortIndex =
            if centreBacks.Length = 0 || goesLong then
                None
            else
                let least =
                    [| 0 .. centreBacks.Length - 1 |] |> Array.minBy (fun i -> pressures.[i], i)

                if pressures.[least] <= layout.GoalKickShortMaxPressers then
                    Some least
                else
                    None

        // Never straddle the ball: stand 0.62 m behind for a short pass (within FootReach) or 3.5 m back for a long kick.
        let gkDepth = if shortIndex.IsSome then 0.62 else 3.5
        let gkMark = clampPoint (float spot.X - gkDepth * d) (float spot.Y)
        put marks taker (target taker RestartRole.Executor gkMark ValueNone)

        centreBacks
        |> Array.iteri (fun i cb ->
            let role =
                if shortIndex = Some i then
                    RestartRole.Receiver
                else
                    RestartRole.Support

            put marks cb (target cb role cbMarks.[i] ValueNone))

        // The two opponents nearest our goal press the centre backs, each on the side of the pitch he is on.
        let pressers =
            opponents
            |> byDistance ownGoal
            |> Array.truncate centreBacks.Length
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        pressers
        |> Array.iteri (fun i p ->
            let cb = centreBacks.[i]

            let y =
                if float cbMarks.[i].Y < 0.0 then
                    -(float layout.GoalKickPressWidth)
                else
                    float layout.GoalKickPressWidth

            let point = clampPoint (o + float layout.GoalKickPressDepth * d) y
            put marks p (target p (RestartRole.Marker cb.SeatPlayer) point ValueNone))

        // A midfielder offers a short option from the edge of the area.
        let shortMid = clampPoint (o + float layout.GoalKickMidfieldDepth * d) 0.0

        ofSide side seats
        |> free marks
        |> Array.filter (fun s ->
            s.SeatProfile.Role = SlotRole.DefensiveMid
            || s.SeatProfile.Role = SlotRole.CenterMid)
        |> byDistance shortMid
        |> Array.truncate 1
        |> Array.iter (fun m -> put marks m (target m RestartRole.ShortOption shortMid ValueNone))

        // Full backs go high and wide, one on each flank.
        let fullBacks =
            ofSide side seats
            |> free marks
            |> Array.filter (fun s -> s.SeatProfile.Role = SlotRole.FullBack)
            |> byDistance ownGoal
            |> Array.truncate 2
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        let fullBackWidth = float layout.GoalKickFullBackWidth

        fullBacks
        |> Array.iteri (fun i fb ->
            let y =
                match fullBacks.Length with
                | 2 -> if i = 0 then -fullBackWidth else fullBackWidth
                | _ ->
                    if float fb.SeatPos.Y < 0.0 then
                        -fullBackWidth
                    else
                        fullBackWidth

            let point = clampPoint (o + float layout.GoalKickFullBackDepth * d) y
            put marks fb (target fb RestartRole.Support point ValueNone))

        let aerialScore (s: Seat) =
            let p = s.SeatProfile

            float p.Heading * float layout.AerialHeadingWeight
            + float p.JumpingReach * float layout.AerialJumpWeight
            + float p.Strength * float layout.AerialStrengthWeight

        let play =
            match shortIndex with
            | Some i -> RestartAction.RestartPass centreBacks.[i].SeatPlayer
            | None ->
                // The best header among the forwards still free; a long kick goes to him wherever he stands.
                let free' = ofSide side seats |> free marks |> outfield

                let forwards =
                    free'
                    |> Array.filter (fun s ->
                        s.SeatProfile.Role = SlotRole.Striker
                        || s.SeatProfile.Role = SlotRole.Winger
                        || s.SeatProfile.Role = SlotRole.AttackingMid)

                let pool = if forwards.Length > 0 then forwards else free'

                match pool |> Array.sortBy (fun s -> -(aerialScore s), s.SeatIndex) |> Array.tryHead with
                | Some forward ->
                    let y =
                        MatchMath.clamp
                            (-(float layout.GoalKickLongMaxWidth))
                            (float layout.GoalKickLongMaxWidth)
                            (float forward.SeatPos.Y)

                    // The kick is aimed in front of the opponents' back line, where the target man and his marker
                    // meet it; dropped short of that line it falls to nobody.
                    let backLine =
                        opponents
                        |> Array.map (fun s -> float s.SeatPos.X * d)
                        |> Array.sortDescending
                        |> Array.tryItem 1
                        |> Option.map (fun x -> (x - float layout.GoalKickLongLineGap) * d)
                        |> Option.defaultValue (o + float layout.GoalKickLongDepth * d)

                    let depth = max (float layout.GoalKickLongDepth) ((backLine - o) * d)
                    let landing = clampPoint (o + depth * d) y
                    put marks forward (target forward RestartRole.Receiver landing (ValueSome landing))

                    // The nearest opponent picks up the target man goal-side of him, so the kick is contested.
                    let goalSide =
                        clampPoint (float landing.X + float layout.GoalKickLongMarkGap * d) (float landing.Y)

                    opponents
                    |> free marks
                    |> byDistance landing
                    |> Array.truncate 1
                    |> Array.iter (fun m ->
                        put marks m (target m (RestartRole.Marker forward.SeatPlayer) goalSide ValueNone))

                    RestartAction.RestartClearance(landing.X, landing.Y)
                | None -> RestartAction.RestartClearance(spot.X + 25.0<meter> * d, spot.Y)

        // Opponents who do not press stay outside the area until the kick is taken.
        opponents
        |> free marks
        |> Array.iter (fun seat ->
            let pushed = awayFrom spot seat.SeatPos (float cfg.BallClearance)
            put marks seat (target seat RestartRole.Support (exitKickerArea ctx side pushed) ValueNone))

        play

    // ---- Penalty ----

    let private penalty
        (ctx: MatchContext)
        (id: RestartId)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let layout = cfg.Layout
        let d = MatchMath.goalDirection side
        let g = float (MatchMath.goalX side)
        let o = float (MatchMath.ownGoalX side)
        let sx = float spot.X

        // The taker stands back on his run-up and walks to the spot after authorization; the controller strikes
        // only once he is in reach of it.
        let runUp =
            clampPoint
                (float spot.X - float layout.PenaltyRunUpDepth * d)
                (float spot.Y + float layout.PenaltyRunUpWidth)

        put marks taker (target taker RestartRole.Executor runUp ValueNone)

        let own = ofSide side seats
        let opp = ofSide (MatchWorld.oppOf side) seats

        opp
        |> Array.tryFind (fun s -> s.SeatProfile.Role = SlotRole.Goalkeeper)
        |> Option.iter (fun gk -> put marks gk (target gk RestartRole.Goalkeeper (clampPoint g 0.0) ValueNone))

        // The arc sits outside the area, and at least the wall distance from the spot. Its nearest points are
        // where the spot's circle leaves the arc line, so the minimum width along it is fixed by geometry.
        let arcX = g - float (Pitch.PenaltyAreaDepth + layout.PenaltyArcMargin) * d
        let requiredFromSpot = float cfg.WallDistance + float cfg.TargetTolerance
        let dxArc = abs (arcX - sx)
        let minAbsY = sqrt (max 0.0 (requiredFromSpot * requiredFromSpot - dxArc * dxArc))
        let arcWidth = float layout.PenaltyArcMaxWidth
        let ballDepth = (g - sx) * d

        let keepOff (y: float) =
            if abs y >= minAbsY then y
            elif y < 0.0 then -minAbsY
            else minAbsY

        // A player already in the area, too close to the spot or nearer the goal line than the ball moves to the arc.
        let legal (p: Vec2) =
            let depth = (g - float p.X) * d

            if
                Pitch.isInPenaltyArea side p.X p.Y
                || distance spot p < requiredFromSpot
                || depth < ballDepth
            then
                clampPoint arcX (keepOff (float p.Y))
            else
                p

        // The two most defensive own outfielders and the most advanced opponent stay back for a counter.
        let restOwn =
            own
            |> free marks
            |> outfield
            |> byDistance (clampPoint o 0.0)
            |> Array.truncate layout.PenaltyRestDefenders

        let advanced =
            opp
            |> free marks
            |> outfield
            |> byDistance (clampPoint o 0.0)
            |> Array.truncate 1

        for s in Array.append restOwn advanced do
            put marks s (target s RestartRole.RestDefence (legal s.SeatPos) ValueNone)

        // Everyone else lines the arc, attackers and defenders alternating from the lower side of the pitch up.
        let attackers =
            own
            |> free marks
            |> outfield
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        let defenders =
            opp
            |> free marks
            |> outfield
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        let line = interleave attackers defenders
        let n = line.Length
        // Split the penalty-arc line cleanly across the left and right flanks outside the 9.15 m circle so no players
        // pile up or clip into each other at +-minAbsY.
        let leftCount = n / 2
        let rightCount = n - leftCount
        let edgeMin = minAbsY + 0.55

        line
        |> Array.iteri (fun i seat ->
            let baseY =
                if i < leftCount then
                    if leftCount <= 1 then
                        -edgeMin - 1.5
                    else
                        -arcWidth + (arcWidth - edgeMin) * float i / float (leftCount - 1)
                else
                    let ri = i - leftCount

                    if rightCount <= 1 then
                        edgeMin + 1.5
                    else
                        edgeMin + (arcWidth - edgeMin) * float ri / float (rightCount - 1)

            // Subtle organic spacing along each flank while guaranteeing >= 1.1 m separation and exact arcX.
            let struct (_, jy) =
                jitterOf id seat.SeatPlayer 31UL (min 0.25 (float cfg.LayoutOrganicJitter * 0.5))

            let py =
                if i < leftCount then
                    MatchMath.clamp -arcWidth -edgeMin (baseY + jy)
                else
                    MatchMath.clamp edgeMin arcWidth (baseY + jy)

            put marks seat (target seat RestartRole.Support (clampPoint arcX py) ValueNone))

        RestartAction.RestartShot(MatchMath.goalX side, 0.0<meter>)

    // ---- Dropped ball ----

    let private droppedBall
        (ctx: MatchContext)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let clearance = float cfg.DroppedBallDistance + float cfg.TargetTolerance

        let standoff = float cfg.Layout.DroppedBallStandoff

        // On his own side of the spot, facing play, his own goal behind him; the referee holds the ball out from the
        // other side (OfficialStand.drop), so the two stand opposite each other whichever way he arrived.
        let ux, uy = -MatchMath.goalDirection side, 0.0

        let wait = clampPoint (float spot.X + ux * standoff) (float spot.Y + uy * standoff)

        put marks taker (target taker RestartRole.Executor wait ValueNone)

        // The dropped ball is played to the nearest team-mate; he is held at the law's distance like everyone else.
        let teammate =
            ofSide side seats
            |> Array.filter (fun s -> s.SeatIndex <> taker.SeatIndex)
            |> byDistance spot
            |> Array.tryHead

        match teammate with
        | Some r ->
            put marks r (target r RestartRole.Receiver (awayFrom spot r.SeatPos clearance) ValueNone)
            RestartAction.RestartPass r.SeatPlayer
        | None -> RestartAction.RestartClearance(spot.X + 15.0<meter> * MatchMath.goalDirection side, spot.Y)

    // ---- Corners and free kicks ----

    /// Aerial threat from the layout weights: a header needs heading, height and strength, in that order of weight.
    let private aerialThreat (cfg: SetPieceLayoutConfig) (s: Seat) : float =
        let p = s.SeatProfile

        float p.Heading * float cfg.AerialHeadingWeight
        + float p.JumpingReach * float cfg.AerialJumpWeight
        + float p.Strength * float cfg.AerialStrengthWeight

    /// Highest key first; equal keys keep the lower seat index, so the same world always names the same layout.
    let private rankedBy (key: Seat -> float) (seats: Seat array) : Seat array =
        seats |> Array.sortBy (fun s -> -(key s), s.SeatIndex)

    /// Players spread evenly across [-spread, spread]; a lone player stands on the centre line.
    let private spreadAt (spread: float) (count: int) (i: int) : float =
        if count <= 1 then
            0.0
        else
            -spread + 2.0 * spread * float i / float (count - 1)

    /// A point the given depth in front of the goal the restart attacks, on the lateral offset y.
    let private atDepth (side: ClubSide) (depth: float) (y: float) : Vec2 =
        clampPoint (float (MatchMath.goalX side) - depth * MatchMath.goalDirection side) y

    /// A point the given depth out from the goal the restart defends, on the lateral offset y.
    let private atOwnDepth (side: ClubSide) (depth: float) (y: float) : Vec2 =
        clampPoint (float (MatchMath.ownGoalX side) + depth * MatchMath.goalDirection side) y

    /// Law 13.2: a spot closer than the wall distance to the goal line between the posts puts the wall on that line.
    let goalLineWall (wallDistance: float<meter>) (side: ClubSide) (spot: Vec2) : bool =
        let dx = float (MatchMath.goalX side) - float spot.X
        let dy = max 0.0 (abs (float spot.Y) - float Pitch.GoalHalfWidth)
        sqrt (dx * dx + dy * dy) < float wallDistance

    /// The unit from the spot to the near post, and the unit across it towards the goal centre. A spot on the near post
    /// has no line to walk, so the goal's own direction stands in for it.
    let private wallFrame (side: ClubSide) (spot: Vec2) : (float * float) * (float * float) =
        let g = float (MatchMath.goalX side)
        let dx = g - float spot.X
        let dy = MatchMath.signOf (float spot.Y) * float Pitch.GoalHalfWidth - float spot.Y
        let len = sqrt (dx * dx + dy * dy)

        let ux, uy =
            if len < 1e-6 then
                (MatchMath.goalDirection side, 0.0)
            else
                (dx / len, dy / len)

        let wx, wy = -uy, ux
        let towardCentre = wx * (g - float spot.X) - wy * float spot.Y
        let s = if towardCentre >= 0.0 then 1.0 else -1.0
        (ux, uy), (s * wx, s * wy)

    /// The places of a wall, the near post's man first. On the ball's line to the near post the wall stands the law's
    /// distance out, every man at least that far from the ball; inside the goal-line distance it stands on the line.
    let private wallPlaces (cfg: SetPieceConfig) (side: ClubSide) (spot: Vec2) (count: int) : Vec2 array =
        let spacing = float cfg.Layout.WallSpacing

        if goalLineWall cfg.WallDistance side spot then
            let sY = MatchMath.signOf (float spot.Y)
            let g = float (MatchMath.goalX side)

            Array.init count (fun k -> clampPoint g (sY * (float Pitch.GoalHalfWidth - float k * spacing)))
        else
            let (ux, uy), (wx, wy) = wallFrame side spot
            let required = float cfg.WallDistance + float cfg.TargetTolerance

            Array.init count (fun k ->
                let across = float k * spacing
                let x = float spot.X + ux * required + wx * across
                let y = float spot.Y + uy * required + wy * across
                awayFrom spot (clampPoint x y) required)

    /// How far a target may lie from the player who must reach it, the same limit RestartRules applies.
    let private reachLimit (cfg: SetPieceConfig) : float =
        float cfg.MaxTargetDistance - float cfg.TargetTolerance

    /// The wall's size: the more central and the nearer the spot, the more men the wall needs. Two outfielders stay
    /// free to mark, so a wall never strips the defence.
    let private wallSize (l: SetPieceLayoutConfig) (side: ClubSide) (spot: Vec2) (defenders: int) : int =
        let range = MatchMath.distanceToGoal side spot.X spot.Y
        let lateral = abs (float spot.Y)
        let inNear = range <= float l.WallNearRange
        let inMid = range <= float l.WallMidRange

        let table =
            if lateral < float l.WallCentralWidth then
                if inNear then l.WallCentralNear
                elif inMid then l.WallCentralMid
                else l.WallCentralFar
            elif lateral < float l.WallWideWidth then
                if inMid then l.WallHalfWideNear else l.WallHalfWideFar
            elif inMid then
                l.WallWideNear
            else
                l.WallWideFar

        min table (max 0 (defenders - l.WallKeptFree))

    /// The attacking and central players make the wall first, so the defenders stay free to mark.
    let private wallPreference (s: Seat) : int =
        match s.SeatProfile.Role with
        | SlotRole.Striker
        | SlotRole.AttackingMid
        | SlotRole.Winger
        | SlotRole.CenterMid -> 0
        | _ -> 1

    /// Each place takes a man who can reach it: a wall man sent further than his reach would have his target cut back
    /// along the line to him, which can leave him inside the wall distance and freeze the restart. Among those who can
    /// reach it, the preferred man nearest the place takes it.
    let private assignWall
        (reach: float)
        (marks: RestartTarget voption array)
        (pool: Seat array)
        (places: Vec2 array)
        : unit =
        let mutable left = pool

        for k in 0 .. places.Length - 1 do
            let place = places.[k]

            let reachable =
                left
                |> Array.filter (fun s -> distance s.SeatPos place <= reach)
                |> Array.sortBy (fun s -> wallPreference s, distance place s.SeatPos, s.SeatIndex)

            match reachable |> Array.tryHead with
            | Some m ->
                put marks m (target m RestartRole.Wall place ValueNone)
                left <- left |> Array.filter (fun s -> s.SeatIndex <> m.SeatIndex)
            | None -> ()

    /// The defender with the best marking takes the runner; aerial threat decides between equal markers.
    let private bestMarker (aerial: Seat -> float) (pool: Seat array) : Seat option =
        pool
        |> Array.sortBy (fun s -> -(float s.SeatProfile.Marking), -(aerial s), s.SeatIndex)
        |> Array.tryHead

    let private isForward (s: Seat) =
        match s.SeatProfile.Role with
        | SlotRole.Striker
        | SlotRole.Winger
        | SlotRole.AttackingMid -> true
        | _ -> false

    let private keeperOf (seats: Seat array) (side: ClubSide) : Seat option =
        ofSide side seats
        |> Array.tryFind (fun s -> s.SeatProfile.Role = SlotRole.Goalkeeper)

    /// The keeper of the side that restarts stays on his line; no restart sends him out.
    let private ownKeeper (seats: Seat array) (side: ClubSide) (marks: RestartTarget voption array) : unit =
        match keeperOf seats side with
        | Some k when ValueOption.isNone marks.[k.SeatIndex] ->
            put marks k (target k RestartRole.Goalkeeper (clampPoint (float (MatchMath.ownGoalX side)) 0.0) ValueNone)
        | _ -> ()

    /// The defending keeper stands on his goal line, a little of the way towards the far post. The restart law puts
    /// a free kick keeper on the line between the posts, so his depth is fixed at the line.
    let private defendingKeeperFreeKick (cfg: SetPieceConfig) (seats: Seat array) (side: ClubSide) (sY: float) =
        let oppSide = MatchWorld.oppOf side
        let y = -sY * cfg.Layout.DirectKeeperFarPost * float Pitch.GoalHalfWidth

        keeperOf seats oppSide |> Option.map (fun k -> k, atDepth side 0.0 y)

    /// Two men stay back against the counter. They are the least aerial defenders, or the two nearest the kicking
    /// side's goal when there are too few defenders to spare.
    let private counterCover
        (l: SetPieceLayoutConfig)
        (side: ClubSide)
        (aerial: Seat -> float)
        (marks: RestartTarget voption array)
        (pool: Seat array)
        : Seat array =
        let count = l.RestDefenceCount

        let backmen =
            pool
            |> Array.filter (fun s -> s.SeatProfile.Role = SlotRole.Defender || s.SeatProfile.Role = SlotRole.FullBack)
            |> Array.sortBy (fun s -> aerial s, s.SeatIndex)
            |> Array.truncate count

        let rest =
            if backmen.Length = count then
                backmen
            else
                pool
                |> byDistance (clampPoint (float (MatchMath.ownGoalX side)) 0.0)
                |> Array.truncate count

        let rest = rest |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        rest
        |> Array.iteri (fun i s ->
            let y = spreadAt (float l.RestDefenceWidth) rest.Length i
            put marks s (target s RestartRole.RestDefence (atOwnDepth side (float l.RestDefenceDepth) y) ValueNone))

        rest

    /// Players with no job on the kicking side, each placed by the given rule.
    let private idleOwn
        (side: ClubSide)
        (seats: Seat array)
        (marks: RestartTarget voption array)
        (place: Seat -> Vec2)
        : unit =
        ofSide side seats
        |> free marks
        |> outfield
        |> Array.iter (fun s -> put marks s (target s RestartRole.Support (place s) ValueNone))

    /// The run each routine sends the best header on. The first two runs after the penalty spot are the far and the near
    /// post in every crossed layout.
    let private leadRun (routine: AttackingRoutine) : int =
        match routine with
        | AttackingRoutine.FarPost -> 1
        | AttackingRoutine.NearPost -> 2
        | AttackingRoutine.Mixed
        | AttackingRoutine.Short -> 0

    /// The runs with the routine's own first: the best header takes it and the ball is aimed at it.
    let private leadWith (routine: AttackingRoutine) (zones: Vec2 array) : Vec2 array =
        let lead = leadRun routine

        if lead > 0 then
            let first = zones.[0]
            zones.[0] <- zones.[lead]
            zones.[lead] <- first

        zones

    /// Forwards who wait up the pitch for a counter while their side defends a set piece.
    let private waitForward
        (l: SetPieceLayoutConfig)
        (side: ClubSide)
        (marks: RestartTarget voption array)
        (count: int)
        (pool: Seat array)
        : unit =
        let candidates =
            if Array.exists isForward pool then
                Array.filter isForward pool
            else
                pool

        candidates
        |> byDistance (atDepth side (float l.CounterDepth) 0.0)
        |> Array.truncate count
        |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)
        |> fun waiting ->
            waiting
            |> Array.iteri (fun i s ->
                let point =
                    atDepth side (float l.CounterDepth) (spreadAt (float l.CounterWidth) waiting.Length i)

                put marks s (target s RestartRole.RestDefence point ValueNone))

    // ---- Corner ----

    /// Late in the match a side that is level or behind sends a fifth runner: the restart is its last real chance.
    let private runnerCount (cfg: SetPieceLayoutConfig) (world: World) (side: ClubSide) : int =
        let ownGoals, oppGoals =
            match side with
            | ClubSide.Home -> world.State.HomeScore, world.State.AwayScore
            | ClubSide.Away -> world.State.AwayScore, world.State.HomeScore

        let minute = SimulationClock.toMatchMinute world.State.Tick

        if minute >= cfg.CornerLateMinute && ownGoals <= oppGoals then
            cfg.CornerLateRunners
        else
            cfg.CornerRunners

    /// A deterministic draw in [0, 1) from the restart's identity and its award tick. The planner is pure, so the same
    /// restart always makes the same choice and replanning cannot reroll it.
    let private unitDraw (id: RestartId) (tick: int<subtick>) : float =
        let (RestartId raw) = id
        let mutable z = raw + uint64 (int tick) * 0x9E3779B97F4A7C15UL
        z <- (z ^^^ (z >>> 30)) * 0xBF58476D1CE4E5B9UL
        z <- (z ^^^ (z >>> 27)) * 0x94D049BB133111EBUL
        z <- z ^^^ (z >>> 31)
        float (z >>> 11) / 9007199254740992.0

    /// Attacking runners attack the corner zones, the best header first; defenders mark each runner from a point goal-side
    /// of his start, and the defence holds the six-yard line, the post and the edge of the box.
    let private corner
        (ctx: MatchContext)
        (world: World)
        (id: RestartId)
        (awardTick: int<subtick>)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let l = cfg.Layout
        let oppSide = MatchWorld.oppOf side
        let d = MatchMath.goalDirection side
        let sY = MatchMath.signOf (float spot.Y)
        let required = float cfg.WallDistance + float cfg.TargetTolerance
        let aerial = aerialThreat l
        let own = ofSide side seats
        let opp = ofSide oppSide seats
        let attack = (MatchWorld.team world side).Tactics.SetPieceAttack
        let defence = (MatchWorld.team world oppSide).Tactics.SetPieceDefence

        // Angled run-up from the corner quadrant (inswinger/outswinger geometry inside pitch bounds) so the taker
        // runs up cleanly while box runners time their staggered attacks into the penalty area.
        let runUpDist = float cfg.CornerTakerOffset
        let isRightFoot = taker.SeatProfile.Morphology.PreferredFoot <> ContactFoot.Left

        let angleRad =
            if (isRightFoot && sY > 0.0) || (not isRightFoot && sY < 0.0) then
                0.42
            else
                0.24

        let takerX = float spot.X - runUpDist * cos angleRad * d
        let takerY = float spot.Y - sY * runUpDist * sin angleRad
        put marks taker (target taker RestartRole.Executor (clampPoint takerX takerY) ValueNone)

        ownKeeper seats side marks

        let runners =
            own
            |> free marks
            |> outfield
            |> rankedBy aerial
            |> Array.truncate (runnerCount l world side)

        let jitter = float cfg.LayoutOrganicJitter

        let startOf (i: int) (seat: Seat) =
            let basePt =
                atDepth side (float l.CornerRunnerStartDepth) (spreadAt (float l.RunnerStartSpread) runners.Length i)

            let struct (jx, jy) = jitterOf id seat.SeatPlayer 41UL jitter
            atDepth side (max 9.5 (float l.CornerRunnerStartDepth + jx)) (float basePt.Y + jy)

        let zones =
            [| atDepth side (float l.CornerSpotRunDepth) 0.0
               atDepth side (float l.CornerFarPostRunDepth) (-sY * float l.CornerFarPostRunWidth)
               atDepth side (float l.CornerNearPostRunDepth) (sY * float l.CornerNearPostRunWidth)
               atDepth side (float l.CornerCentreRunDepth) (sY * float l.CornerCentreRunWidth)
               atDepth side (float l.CornerFarEdgeRunDepth) (-sY * float l.CornerFarEdgeRunWidth) |]

        let draw = unitDraw id awardTick
        let short = float cfg.CornerShortChance
        // What is left of the draw once the short corner has taken its share picks where a swung one goes.
        let swung = (draw - short) / max 1e-9 (1.0 - short)

        let delivery =
            if leadRun attack > 0 then
                leadRun attack
            elif swung < l.CornerNearPostShare then
                2
            elif swung < l.CornerNearPostShare + l.CornerCentreShare then
                3
            elif swung < l.CornerNearPostShare + l.CornerCentreShare + l.CornerFarPostShare then
                1
            else
                0

        // The best header attacks the ball: he takes the zone it is swung to and the man who had that zone takes his.
        let zoneOf i =
            if i = 0 then zones[delivery]
            elif i = delivery then zones[0]
            else zones[i]

        runners
        |> Array.iteri (fun i r -> put marks r (target r RestartRole.Runner (startOf i r) (ValueSome(zoneOf i))))

        let shortPoint =
            atDepth side (float l.CornerShortDepth) (sY * (float Pitch.HalfWidth - float l.CornerShortInset))

        let shortOption =
            let playsShort =
                match attack with
                | AttackingRoutine.Short -> true
                | AttackingRoutine.Mixed -> draw < short
                | AttackingRoutine.NearPost
                | AttackingRoutine.FarPost -> false

            if playsShort then
                own |> free marks |> outfield |> byDistance shortPoint |> Array.tryHead
            else
                None

        shortOption
        |> Option.iter (fun s -> put marks s (target s RestartRole.ShortOption shortPoint ValueNone))

        counterCover l side aerial marks (own |> free marks |> outfield) |> ignore

        // Two more men wait on the edge of the box for a second ball.
        let secondBall =
            own
            |> free marks
            |> outfield
            |> byDistance (atDepth side (float l.CornerSecondBallDepth) 0.0)
            |> Array.truncate l.CornerSecondBallCount
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        secondBall
        |> Array.iteri (fun i s ->
            let y = spreadAt (float l.CornerSecondBallWidth) secondBall.Length i
            let struct (jx, jy) = jitterOf id s.SeatPlayer 47UL jitter

            put
                marks
                s
                (target s RestartRole.Support (atDepth side (float l.CornerSecondBallDepth + jx) (y + jy)) ValueNone))

        idleOwn side seats marks (fun s ->
            let y =
                MatchMath.clamp (-(float l.SupportWidth)) (float l.SupportWidth) (float s.SeatPos.Y)

            atDepth side (float l.CornerSupportDepth) y)

        // Defending side.
        keeperOf seats oppSide
        |> Option.iter (fun k ->
            put
                marks
                k
                (target
                    k
                    RestartRole.Goalkeeper
                    (atDepth side (float l.CornerKeeperDepth) (-sY * float l.CornerKeeperFarPost))
                    ValueNone))

        let zonalCount, zonalWidth, markers =
            match defence with
            | DefendingRoutine.Mixed -> l.CornerZonalCount, float l.CornerZonalWidth, runners.Length
            | DefendingRoutine.Zonal -> l.CornerFullZonalCount, float l.CornerFullZonalWidth, l.CornerFullZonalMarkers
            | DefendingRoutine.ManToMan -> l.CornerManMarkZonalCount, float l.CornerZonalWidth, runners.Length
            | DefendingRoutine.StayForward -> l.CornerStayForwardZonalCount, float l.CornerZonalWidth, runners.Length

        // The two who wait are chosen before the box takes its men, or the tallest forward would be called back to it.
        if defence = DefendingRoutine.StayForward then
            waitForward l side marks l.StayForwardCount (opp |> free marks |> outfield)

        opp
        |> free marks
        |> outfield
        |> rankedBy aerial
        |> Array.truncate zonalCount
        |> Array.iteri (fun i s ->
            // The best header takes the near post; keep exact zonal depth X (verified by layout tests) with organic Y spread.
            let struct (_, jy) = jitterOf id s.SeatPlayer 53UL (jitter * 0.65)
            let y = -sY * spreadAt zonalWidth zonalCount i + jy
            let p = atDepth side (float l.CornerZonalDepth) y
            put marks s (target s RestartRole.ZonalDefender (awayFrom spot p required) ValueNone))

        let postPoint =
            atDepth side (float l.CornerPostGuardDepth) (sY * float l.CornerPostGuardWidth)

        opp
        |> free marks
        |> outfield
        |> byDistance postPoint
        |> Array.tryHead
        |> Option.iter (fun s -> put marks s (target s RestartRole.PostGuard postPoint ValueNone))

        runners
        |> Array.truncate markers
        |> Array.iteri (fun i r ->
            match opp |> free marks |> outfield |> bestMarker aerial with
            | Some m ->
                let point =
                    goalSidePoint (startOf i r) (MatchMath.goalX side) (float l.MarkerGoalSideDepth)

                put marks m (target m (RestartRole.Marker r.SeatPlayer) point ValueNone)
            | None -> ())

        if defence <> DefendingRoutine.StayForward then
            waitForward l side marks 1 (opp |> free marks |> outfield)

        let edgePoint = atDepth side (float l.CornerEdgeGuardDepth) 0.0

        opp
        |> free marks
        |> outfield
        |> byDistance edgePoint
        |> Array.tryHead
        |> Option.iter (fun s -> put marks s (target s RestartRole.Support edgePoint ValueNone))

        // Marking man to man leaves nobody on the edge free either: the men waiting for the second ball are taken too.
        if defence = DefendingRoutine.ManToMan then
            secondBall
            |> Array.iteri (fun i r ->
                let position =
                    atDepth
                        side
                        (float l.CornerSecondBallDepth)
                        (spreadAt (float l.CornerSecondBallWidth) secondBall.Length i)

                opp
                |> free marks
                |> outfield
                |> bestMarker aerial
                |> Option.iter (fun m ->
                    let point =
                        goalSidePoint position (MatchMath.goalX side) (float l.MarkerGoalSideDepth)

                    put marks m (target m (RestartRole.Marker r.SeatPlayer) point ValueNone)))

        opp
        |> free marks
        |> Array.iter (fun s -> put marks s (target s RestartRole.Support (awayFrom spot s.SeatPos required) ValueNone))

        match shortOption with
        | Some s -> RestartAction.RestartPass s.SeatPlayer
        | None -> RestartAction.RestartCross(zones[delivery].X, zones[delivery].Y)

    // ---- Direct free kick ----

    /// A direct free kick: a wall on the line to the near post, a keeper on his line, a decoy at the ball, three
    /// rebound attackers in the box and the defenders marking them.
    let private directFreeKick
        (ctx: MatchContext)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let l = cfg.Layout
        let oppSide = MatchWorld.oppOf side
        let d = MatchMath.goalDirection side
        let g = float (MatchMath.goalX side)
        let sY = MatchMath.signOf (float spot.Y)
        let required = float cfg.WallDistance + float cfg.TargetTolerance
        let aerial = aerialThreat l
        let own = ofSide side seats
        let opp = ofSide oppSide seats
        let (ux, uy), (wx, wy) = wallFrame side spot

        // Run-up cleanly aligned behind the ball along the ball-to-goal vector with a natural striking angle.
        let runUp =
            clampPoint
                (float spot.X - ux * float l.DirectFreeKickRunUpDepth
                 + wx * float l.DirectFreeKickRunUpWidth * 0.45)
                (float spot.Y - uy * float l.DirectFreeKickRunUpDepth
                 + wy * float l.DirectFreeKickRunUpWidth * 0.45)

        put marks taker (target taker RestartRole.Executor runUp ValueNone)
        ownKeeper seats side marks

        // Place the decoy on the opposite lateral side of the ball so two takers never bunch together on one side.
        own
        |> free marks
        |> outfield
        |> rankedBy (fun s -> float s.SeatProfile.FreeKick)
        |> Array.tryHead
        |> Option.iter (fun s ->
            let x = float spot.X - ux * float l.DecoyBehindBall - wx * float l.DecoyLateral
            let y = float spot.Y - uy * float l.DecoyBehindBall - wy * float l.DecoyLateral
            put marks s (target s RestartRole.Decoy (clampPoint x y) ValueNone))

        let defenders = opp |> free marks |> outfield
        let places = wallPlaces cfg side spot (wallSize l side spot defenders.Length)
        assignWall (reachLimit cfg) marks defenders places

        // FIFA Law 13.2: attacking players must remain at least 1 m clear of a wall of 3+ defenders.
        if places.Length > 0 then
            let last = places.[places.Length - 1]

            let clearance =
                max (float l.WallEndOffset) (if places.Length >= 3 then 1.35 else 1.0)

            let point =
                clampPoint (float last.X + wx * clearance) (float last.Y + wy * clearance)

            own
            |> free marks
            |> outfield
            |> byDistance point
            |> Array.tryHead
            |> Option.iter (fun s -> put marks s (target s RestartRole.Support point ValueNone))

        let boxRunners =
            own
            |> free marks
            |> outfield
            |> rankedBy aerial
            |> Array.truncate l.BoxRunnerCount
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        let boxY (i: int) =
            spreadAt (float l.BoxRunnerWidth) boxRunners.Length i

        boxRunners
        |> Array.iteri (fun i s ->
            let y = boxY i

            put
                marks
                s
                (target
                    s
                    RestartRole.Runner
                    (atDepth side (float l.BoxRunnerDepth) y)
                    (ValueSome(atDepth side (float l.BoxRunnerRunDepth) y))))

        counterCover l side aerial marks (own |> free marks |> outfield) |> ignore

        idleOwn side seats marks (fun s ->
            let depth =
                MatchMath.clamp (float l.LeftoverMinDepth) (float l.LeftoverMaxDepth) ((g - float s.SeatPos.X) * d)

            atDepth side depth (float s.SeatPos.Y))

        // Defending side: the keeper, the wall (already placed), a marker for each box runner and the rest on the edge.
        defendingKeeperFreeKick cfg seats side (float sY)
        |> Option.iter (fun (k, p) -> put marks k (target k RestartRole.Goalkeeper p ValueNone))

        boxRunners
        |> Array.iteri (fun i r ->
            match opp |> free marks |> outfield |> bestMarker aerial with
            | Some m ->
                let point =
                    goalSidePoint
                        (atDepth side (float l.BoxRunnerDepth) (boxY i))
                        (MatchMath.goalX side)
                        (float l.MarkerGoalSideDepth)

                put marks m (target m (RestartRole.Marker r.SeatPlayer) (awayFrom spot point required) ValueNone)
            | None -> ())

        // Keep non-wall players cleanly clear of the wall (no stacking inches behind wall defenders' shoulders).
        if places.Length > 0 then
            for i in 0 .. marks.Length - 1 do
                match marks.[i] with
                | ValueSome t when t.Role <> RestartRole.Wall && t.Role <> RestartRole.Goalkeeper ->
                    let mutable pos = t.Position

                    for w in places do
                        let dx = float pos.X - float w.X
                        let dy = float pos.Y - float w.Y
                        let dist = sqrt (dx * dx + dy * dy)

                        if dist < 1.35 then
                            let px = if dist > 1e-4 then dx / dist else ux
                            let py = if dist > 1e-4 then dy / dist else uy
                            let nudged = clampPoint (float w.X + px * 1.45) (float w.Y + py * 1.45)

                            pos <-
                                if t.Side = oppSide then
                                    awayFrom spot nudged required
                                else
                                    nudged

                    if pos <> t.Position then
                        marks.[i] <- ValueSome { t with Position = pos }
                | _ -> ()

        let zonal =
            opp
            |> free marks
            |> outfield
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        zonal
        |> Array.iteri (fun i s ->
            let p =
                atDepth side (float l.DirectZonalDepth) (spreadAt (float l.DefenceLineSpread) zonal.Length i)

            put marks s (target s RestartRole.ZonalDefender (awayFrom spot p required) ValueNone))

        RestartAction.RestartShot(MatchMath.goalX side, 0.0<meter>)

    // ---- Crossed free kick ----

    /// A crossed free kick: the defence holds a line between 11 and 20 m from goal, the attackers start on it as they
    /// would for a corner, and a two-man wall stands on the near-post line.
    let private crossedFreeKick
        (ctx: MatchContext)
        (world: World)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let l = cfg.Layout
        let oppSide = MatchWorld.oppOf side
        let d = MatchMath.goalDirection side
        let sY = MatchMath.signOf (float spot.Y)
        let required = float cfg.WallDistance + float cfg.TargetTolerance
        let aerial = aerialThreat l
        let own = ofSide side seats
        let opp = ofSide oppSide seats

        let depthOfSpot = (float (MatchMath.goalX side) - float spot.X) * d

        let lineDepth =
            MatchMath.clamp
                (float l.CrossLineMinDepth)
                (float l.CrossLineMaxDepth)
                (depthOfSpot - float l.CrossLineMargin)

        put marks taker (target taker RestartRole.Executor spot ValueNone)
        ownKeeper seats side marks

        // No wall shuts a post here, so he guards both from near the middle, a step or two off his line for the cross;
        // a kick closer than the distance lets him stand nowhere but on it.
        keeperOf seats oppSide
        |> Option.iter (fun k ->
            let y = -(float sY) * float l.CrossKeeperFarPost
            let out = atDepth side (float l.CrossKeeperDepth) y

            let p =
                if MatchMath.dist out.X out.Y spot.X spot.Y >= required then
                    out
                else
                    atDepth side 0.0 y

            put marks k (target k RestartRole.Goalkeeper p ValueNone))

        let defenders = opp |> free marks |> outfield
        let wallCount = min l.CrossedWallPlayers (max 0 (defenders.Length - l.WallKeptFree))
        let places = wallPlaces cfg side spot wallCount
        assignWall (reachLimit cfg) marks defenders places

        let runners =
            own
            |> free marks
            |> outfield
            |> rankedBy aerial
            |> Array.truncate l.CrossRunners

        let startOf (i: int) =
            atDepth side lineDepth (spreadAt (float l.RunnerStartSpread) runners.Length i)

        let zones =
            [| atDepth side (float l.CrossSpotRunDepth) 0.0
               atDepth side (float l.CrossFarPostRunDepth) (-sY * float l.CrossFarPostRunWidth)
               atDepth side (float l.CrossNearPostRunDepth) (sY * float l.CrossNearPostRunWidth)
               atDepth side (float l.CrossCentreRunDepth) 0.0 |]
            |> leadWith (MatchWorld.team world side).Tactics.SetPieceAttack

        runners
        |> Array.iteri (fun i r -> put marks r (target r RestartRole.Runner (startOf i) (ValueSome zones.[i])))

        let defence = (MatchWorld.team world oppSide).Tactics.SetPieceDefence

        if defence = DefendingRoutine.StayForward then
            waitForward l side marks l.StayForwardCount (opp |> free marks |> outfield)

        // Every defender who does not mark already holds the line here, so man to man adds nothing to the usual mix and
        // only a zonal side does without its markers.
        let marked =
            if defence = DefendingRoutine.Zonal then
                Array.empty
            else
                runners

        marked
        |> Array.iteri (fun i r ->
            match opp |> free marks |> outfield |> bestMarker aerial with
            | Some m ->
                let point =
                    goalSidePoint (startOf i) (MatchMath.goalX side) (float l.MarkerGoalSideDepth)

                put marks m (target m (RestartRole.Marker r.SeatPlayer) point ValueNone)
            | None -> ())

        let line =
            opp
            |> free marks
            |> outfield
            |> Array.sortBy (fun s -> float s.SeatPos.Y, s.SeatIndex)

        line
        |> Array.iteri (fun i s ->
            let p = atDepth side lineDepth (spreadAt (float l.DefenceLineSpread) line.Length i)
            put marks s (target s RestartRole.ZonalDefender (awayFrom spot p required) ValueNone))

        counterCover l side aerial marks (own |> free marks |> outfield) |> ignore

        idleOwn side seats marks (fun s ->
            let y =
                MatchMath.clamp (-(float l.SupportWidth)) (float l.SupportWidth) (float s.SeatPos.Y)

            atDepth side (float l.CornerSupportDepth) y)

        RestartAction.RestartCross(zones.[0].X, zones.[0].Y)

    // ---- Short free kick ----

    /// A free kick from a distance the defence does not need to be walled for: the ball goes to the least pressed of the
    /// nearest outfielders in the passing band.
    let private shortFreeKick
        (ctx: MatchContext)
        (seats: Seat array)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let cfg = ctx.Config.SetPiece
        let l = cfg.Layout
        let oppSide = MatchWorld.oppOf side
        let d = MatchMath.goalDirection side
        let required = float cfg.WallDistance + float cfg.TargetTolerance
        let own = ofSide side seats
        let opp = ofSide oppSide seats
        let opponents = outfield opp

        put marks taker (target taker RestartRole.Executor spot ValueNone)
        ownKeeper seats side marks

        defendingKeeperFreeKick cfg seats side (float (MatchMath.signOf (float spot.Y)))
        |> Option.iter (fun (k, p) -> put marks k (target k RestartRole.Goalkeeper p ValueNone))

        let nearest = own |> free marks |> outfield |> byDistance spot

        let minD = float l.ShortPassMinDistance
        let maxD = float l.ShortPassMaxDistance

        let inBand =
            nearest
            |> Array.filter (fun s ->
                let dist = distance spot s.SeatPos
                dist >= minD && dist <= maxD)
            |> Array.truncate l.ShortPassCandidates

        let candidates =
            if inBand.Length > 0 then
                inBand
            else
                Array.truncate 1 nearest

        let pressure (s: Seat) =
            countWithin opponents s.SeatPos (float l.ThrowInPressureRadius)

        match candidates |> Array.sortBy (fun s -> pressure s, s.SeatIndex) |> Array.tryHead with
        | Some receiver ->
            // With nobody in reach the nearest man comes to meet the ball: a long ball to where he stands is not short.
            let gap = distance spot receiver.SeatPos

            let point =
                if gap <= maxD then
                    receiver.SeatPos
                else
                    let share = maxD / gap

                    Vec2.create
                        (spot.X + (receiver.SeatPos.X - spot.X) * share)
                        (spot.Y + (receiver.SeatPos.Y - spot.Y) * share)

            put marks receiver (target receiver RestartRole.Receiver point ValueNone)

            own
            |> free marks
            |> Array.iter (fun s ->
                put
                    marks
                    s
                    (target s RestartRole.Support (awayFrom spot s.SeatPos (float cfg.BallClearance)) ValueNone))

            opp
            |> free marks
            |> Array.iter (fun s ->
                put marks s (target s RestartRole.Support (awayFrom spot s.SeatPos required) ValueNone))

            RestartAction.RestartPass receiver.SeatPlayer
        | None -> RestartAction.RestartClearance(spot.X + 15.0<meter> * d, spot.Y)

    /// The restart a free kick takes: the play follows the spot, and the layout is built for that play.
    let private freeKick
        (ctx: MatchContext)
        (world: World)
        (seats: Seat array)
        (kind: SetPieceKind)
        (side: ClubSide)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        : RestartAction =
        let routine = (MatchWorld.team world side).Tactics.SetPieceAttack

        match SetPieceTakers.freeKickPlay ctx routine side kind spot with
        | SetPieceTakers.FreeKickPlay.Direct -> directFreeKick ctx seats side spot taker marks
        | SetPieceTakers.FreeKickPlay.Crossed -> crossedFreeKick ctx world seats side spot taker marks
        | SetPieceTakers.FreeKickPlay.Short -> shortFreeKick ctx seats side spot taker marks

    /// A touch from anyone but the executor cancels the strike, so every other target stands clear of the spot: own
    /// players by the ball clearance, opponents by the wall distance. Walls keep their places, since a goal-line wall
    /// must stay on the line whatever its distance.
    let private keepClear
        (ctx: MatchContext)
        (side: ClubSide)
        (spot: Vec2)
        (seats: Seat array)
        (marks: RestartTarget voption array)
        : unit =
        let cfg = ctx.Config.SetPiece

        for seat in seats do
            match marks.[seat.SeatIndex] with
            | ValueSome t when
                t.Role <> RestartRole.Executor
                && t.Role <> RestartRole.Goalkeeper
                && t.Role <> RestartRole.Wall
                ->
                let required =
                    if seat.SeatSide = side then
                        float cfg.BallClearance
                    else
                        float cfg.WallDistance + float cfg.TargetTolerance

                marks.[seat.SeatIndex] <-
                    ValueSome
                        { t with
                            Position = awayFrom spot t.Position required }
            | _ -> ()

    /// Stands the taker of a long kick back for his run-up, on the line to where the ball goes and off to the side of
    /// the foot he strikes with.
    let private standBack
        (ctx: MatchContext)
        (spot: Vec2)
        (taker: Seat)
        (marks: RestartTarget voption array)
        (play: RestartAction)
        : unit =
        let l = ctx.Config.SetPiece.Layout

        let toward =
            match play with
            | RestartAction.RestartPass receiver ->
                marks
                |> Array.tryPick (function
                    | ValueSome t when t.Player = receiver -> Some t.Position
                    | _ -> None)
            | RestartAction.RestartCross(x, y)
            | RestartAction.RestartClearance(x, y) -> Some(Vec2.create x y)
            // A shot at goal has a run-up of its own.
            | RestartAction.RestartShot _ -> None

        match toward, marks.[taker.SeatIndex] with
        | Some point, ValueSome mark when distance spot point >= float l.LongKickDistance ->
            let away = distance spot point
            let ux = (float point.X - float spot.X) / away
            let uy = (float point.Y - float spot.Y) / away

            let side =
                if taker.SeatProfile.Morphology.PreferredFoot = ContactFoot.Left then
                    -1.0
                else
                    1.0

            let depth, width = float l.LongKickRunUpDepth, side * float l.LongKickRunUpWidth

            marks.[taker.SeatIndex] <-
                ValueSome
                    { mark with
                        Position =
                            clampPoint (float spot.X - ux * depth - uy * width) (float spot.Y - uy * depth + ux * width) }
        | _ -> ()

    /// Whether a restart brings the ball into the box, which is where a routine has something to decide: a corner, or a
    /// free kick from where it would be crossed.
    let delivered (ctx: MatchContext) (kind: SetPieceKind) (side: ClubSide) (spot: Vec2) : bool =
        match kind with
        | SetPieceKind.Corner -> true
        | SetPieceKind.FreeKick
        | SetPieceKind.IndirectFreeKick ->
            SetPieceTakers.freeKickPlay ctx AttackingRoutine.Mixed side kind spot = SetPieceTakers.FreeKickPlay.Crossed
        | _ -> false

    /// The routines a restart is taken and defended with, when a manager chose one and the restart has room for it.
    let routines (ctx: MatchContext) (world: World) (kind: SetPieceKind) (side: ClubSide) (spot: Vec2) =
        let delivered = delivered ctx kind side spot
        let attack = (MatchWorld.team world side).Tactics.SetPieceAttack
        let oppSide = MatchWorld.oppOf side
        let defence = (MatchWorld.team world oppSide).Tactics.SetPieceDefence

        [ if delivered && attack <> AttackingRoutine.Mixed then
              yield side, RoutineCall.Attack attack

          if delivered && defence <> DefendingRoutine.Mixed then
              yield oppSide, RoutineCall.Defend defence ]

    // ---- Entry point ----

    /// The layout of a restart: every participant's role, mark and the play that follows. ValueNone when the taker is
    /// not on the pitch.
    let plan
        (ctx: MatchContext)
        (world: World)
        (id: RestartId)
        (awardTick: int<subtick>)
        (kind: SetPieceKind)
        (side: ClubSide)
        (spot: Vec2)
        (taker: int)
        : Layout voption =
        let seats = allSeats ctx world side

        match ofSide side seats |> Array.tryFind (fun s -> s.SeatSlot = taker) with
        | None -> ValueNone
        | Some takerSeat ->
            let marks: RestartTarget voption array = Array.create seats.Length ValueNone
            let cfg = ctx.Config.SetPiece
            let reach = float cfg.MaxTargetDistance - float cfg.TargetTolerance
            let ballClearance = float cfg.BallClearance

            let play, clearance =
                match kind with
                | SetPieceKind.ThrowIn -> throwIn ctx id seats side spot takerSeat marks, ballClearance
                | SetPieceKind.KickOff -> kickOff ctx id seats side spot takerSeat marks, ballClearance
                | SetPieceKind.GoalKick -> goalKick ctx awardTick seats side spot takerSeat marks, ballClearance
                | SetPieceKind.Penalty ->
                    penalty ctx id seats side spot takerSeat marks, float cfg.WallDistance + float cfg.TargetTolerance
                | SetPieceKind.Corner -> corner ctx world id awardTick seats side spot takerSeat marks, ballClearance
                | SetPieceKind.FreeKick
                | SetPieceKind.IndirectFreeKick ->
                    freeKick ctx world seats kind side spot takerSeat marks, ballClearance
                | _ ->
                    droppedBall ctx seats side spot takerSeat marks,
                    float cfg.DroppedBallDistance + float cfg.TargetTolerance

            match kind with
            | SetPieceKind.Corner
            | SetPieceKind.FreeKick
            | SetPieceKind.IndirectFreeKick -> keepClear ctx side spot seats marks
            | _ -> ()

            match kind with
            | SetPieceKind.GoalKick
            | SetPieceKind.FreeKick
            | SetPieceKind.IndirectFreeKick -> standBack ctx spot takerSeat marks play
            | _ -> ()

            let held (t: RestartTarget) =
                t.Role = RestartRole.Executor
                || t.Role = RestartRole.Goalkeeper
                || t.Role = RestartRole.Wall

            let guard (seat: Seat) (t: RestartTarget) =
                if seat.SeatSide = side || held t then
                    t.Position
                else
                    opponentMark cfg kind spot t.Position

            ValueSome(finish seats marks spot clearance reach guard play)
