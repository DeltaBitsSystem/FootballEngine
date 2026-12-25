namespace FootballEngine.Core.Match

open FootballEngine

/// Aerial play. While a ball is in the air, the players who can meet its path with their heads run to the point
/// where they would meet it. When two sides can reach it within the contest window, the ball goes to the head that
/// meets it first: run, jump timing, reach and strength. The winner heads it, a keeper in his box claims it, or it is
/// left to fall to the feet. The claim is kept on World for the body to read; the strike itself goes through BallFootContact.
module AerialPlay =

    /// A player who can meet the flight, and the earliest tick at which he can.
    [<Struct>]
    type private Candidate =
        { Side: ClubSide
          Slot: int
          Tick: int
          MeetX: float
          MeetY: float
          Keeper: bool }

    let private zeroSpin: AngularVelocity =
        { Top = 0.0<radianPerSecond>
          Side = 0.0<radianPerSecond>
          Roll = 0.0<radianPerSecond> }

    let private inOwnBox (side: ClubSide) (x: float) (y: float) : bool =
        abs (x - float (MatchMath.ownGoalX side)) <= float Pitch.PenaltyAreaDepth
        && abs y <= float Pitch.PenaltyAreaHalfWidth

    /// Distance a player who starts from rest covers in `seconds` on his force-velocity curve. A claim is only made
    /// when the claimant can get to the meeting point on his own legs, not at once.
    let private coverable (tau: float) (top: float) (seconds: float) : float =
        Locomotion.distanceFromRest top tau seconds

    let private runSpeed (ctx: SystemContext) (profile: PlayerProfile) : float =
        float ctx.Ctx.Config.Aerial.AerialPaceBase
        + float ctx.Ctx.Config.Aerial.AerialPaceGain * float profile.Pace / 100.0

    /// The ball's flight for the next `ticks` ticks, stepped with the integrator that then flies it.
    /// Per-thread scratch for the flight prediction and its candidates. An uncontested long pass is re-read every
    /// tick it is in the air until a rival can reach it, so fresh arrays there were most of a match's allocation.
    type private Scratch() =
        member val Found = ResizeArray<Candidate>()
        member val Shortlisted = ResizeArray<Candidate>(6)

    let private scratch = new System.Threading.ThreadLocal<Scratch>(fun () -> Scratch())

    let inline private sampleOf (m: BallDynamics.Motion) : AerialSample =
        { Px = m.X
          Py = m.Y
          Pz = m.Z
          Pvx = m.Vx
          Pvy = m.Vy
          Pvz = m.Vz }

    /// The flight over the next `ticks` ticks. The array is owned by `world.AerialCache` and is valid until the next call;
    /// only its first `validCount` samples belong to this flight.
    let private predict
        (ctx: SystemContext)
        (world: World)
        (flight: ActionId)
        (ticks: int)
        : struct (System.ArraySegment<AerialSample> * int) =
        let cfg = ctx.Ctx.Config.Ball
        let dt = float (SimulationClock.dt ctx.Clock)
        let spinDecay = cfg.SpinDecay ** dt
        let stopCutoff = float cfg.StopSpeedCutoff
        let own = world.AerialCache
        let now = world.State.Tick
        let mutable state = BallDynamics.motionOf world.State.Ball

        let window = ticks + 1

        if own.Samples.Length <> 2 * window then
            own.Samples <- Array.zeroCreate<AerialSample> (2 * window)
            own.Offset <- 0
            own.CachedValidCount <- 0

        let storage = own.Samples

        let canShift =
            own.CachedFlight = flight
            && own.CachedTick = now - 1<subtick>
            && own.CachedValidCount >= 2
            && own.HasEndMotion
            && (let s1 = storage[own.Offset + 1]

                abs (state.X - s1.Px) < 1e-3
                && abs (state.Y - s1.Py) < 1e-3
                && abs (state.Z - s1.Pz) < 1e-3
                && abs (state.Vx - s1.Pvx) < 1e-2
                && abs (state.Vy - s1.Pvy) < 1e-2
                && abs (state.Vz - s1.Pvz) < 1e-2)

        if canShift then
            let prevCount = own.CachedValidCount

            if own.Offset + 1 + window > storage.Length then
                System.Array.Copy(storage, own.Offset + 1, storage, 0, prevCount - 1)
                own.Offset <- 0
            else
                own.Offset <- own.Offset + 1

            let samples = System.ArraySegment(storage, own.Offset, window)
            storage[own.Offset] <- sampleOf state

            if not own.CachedSettled && prevCount - 1 <= ticks then
                let mutable endState: BallDynamics.Motion =
                    { X = own.EndX
                      Y = own.EndY
                      Z = own.EndZ
                      Vx = own.EndVx
                      Vy = own.EndVy
                      Vz = own.EndVz
                      Wx = own.EndWx
                      Wy = own.EndWy
                      Wz = own.EndWz }

                BallDynamics.advanceWithDecay cfg dt spinDecay (now + (prevCount - 1) * 1<subtick>) &endState
                |> ignore

                storage[own.Offset + prevCount - 1] <- sampleOf endState
                own.CachedSettled <- endState.Z <= 0.0 && abs endState.Vz <= stopCutoff
                own.EndX <- endState.X
                own.EndY <- endState.Y
                own.EndZ <- endState.Z
                own.EndVx <- endState.Vx
                own.EndVy <- endState.Vy
                own.EndVz <- endState.Vz
                own.EndWx <- endState.Wx
                own.EndWy <- endState.Wy
                own.EndWz <- endState.Wz
                own.CachedTick <- now
                struct (samples, prevCount)
            else
                let validCount = prevCount - 1
                own.CachedValidCount <- validCount
                own.CachedTick <- now
                struct (samples, validCount)
        else
            own.Offset <- 0
            let samples = System.ArraySegment(storage, 0, window)
            storage[0] <- sampleOf state
            let mutable validCount = 1
            let mutable settled = state.Z <= 0.0 && abs state.Vz <= stopCutoff
            let mutable i = 1

            // Once the ball settles into a ground roll (Z = 0, |Vz| <= StopSpeedCutoff), it stays at Z = 0, Vz = 0
            // forever: neither candidatesOf (head height) nor dropPoints (Vz < 0) can ever match a later tick.
            while not settled && i <= ticks do
                BallDynamics.advanceWithDecay cfg dt spinDecay (now + i * 1<subtick>) &state
                |> ignore

                storage[i] <- sampleOf state
                validCount <- i + 1
                settled <- state.Z <= 0.0 && abs state.Vz <= stopCutoff
                i <- i + 1

            own.CachedFlight <- flight
            own.CachedTick <- now
            own.CachedValidCount <- validCount
            own.CachedSettled <- settled
            own.HasEndMotion <- true
            own.EndX <- state.X
            own.EndY <- state.Y
            own.EndZ <- state.Z
            own.EndVx <- state.Vx
            own.EndVy <- state.Vy
            own.EndVz <- state.Vz
            own.EndWx <- state.Wx
            own.EndWy <- state.Wy
            own.EndWz <- state.Wz
            struct (samples, validCount)

    /// For every player who can meet the flight, the first tick his head (or a keeper's hands) can meet its path. A
    /// player is only in the contest if he can reach that point in time, at his running speed and his reach.
    let private candidatesOf
        (ctx: SystemContext)
        (world: World)
        (samples: System.ArraySegment<AerialSample>)
        (sampleCount: int)
        (earliest: int)
        : ResizeArray<Candidate> =
        let found = scratch.Value.Found
        found.Clear()
        let aerial = ctx.Ctx.Config.Aerial
        let perSecond = float ctx.Clock.SubTicksPerSecond
        let radius = float world.State.Ball.Radius
        let movement = ctx.Ctx.Config.Movement
        let contestRadius = float aerial.ContestRadius
        let contestRadiusSq = contestRadius * contestRadius
        let lastTouch = world.State.Ball.LastTouch
        let startTick = max 0 earliest

        // Precompute the Z-valid window and its 2D bounding box once; ticks where the ball is below any head band or
        // above any keeper jump cannot produce a contact, and players outside that 2D box cannot be within contestRadius.
        let mutable minX = System.Double.PositiveInfinity
        let mutable maxX = System.Double.NegativeInfinity
        let mutable minY = System.Double.PositiveInfinity
        let mutable maxY = System.Double.NegativeInfinity
        let mutable firstZTick = sampleCount
        let mutable lastZTick = -1

        for i = startTick to sampleCount - 1 do
            let s = samples[i]
            let z = s.Pz + radius

            if z >= 0.4 && z <= 5.0 then
                if i < firstZTick then
                    firstZTick <- i

                lastZTick <- i

                if s.Px < minX then
                    minX <- s.Px

                if s.Px > maxX then
                    maxX <- s.Px

                if s.Py < minY then
                    minY <- s.Py

                if s.Py > maxY then
                    maxY <- s.Py

        if firstZTick > lastZTick then
            found
        else
            let boundMinX = minX - contestRadius
            let boundMaxX = maxX + contestRadius
            let boundMinY = minY - contestRadius
            let boundMaxY = maxY + contestRadius
            let invPerSecond = 1.0 / perSecond

            let tau = float movement.SprintTau

            for side in MatchWorld.sides do
                let team = MatchWorld.team world side
                let frame = team.Frame
                let slots = MatchWorld.activeSlots frame

                for si = 0 to slots.Length - 1 do
                    let slot = slots[si]
                    let x0 = float frame.PosX[slot]
                    let y0 = float frame.PosY[slot]

                    if x0 >= boundMinX && x0 <= boundMaxX && y0 >= boundMinY && y0 <= boundMaxY then
                        let profile = MatchWorld.profileOf ctx.Ctx side slot
                        let pid = team.RosterIds[slot]

                        let keeperInBox =
                            profile.IsGK
                            && inOwnBox side x0 y0
                            && not (MatchWorld.handsBarred ctx.Ctx world side)

                        // A keeper whose hands are already committed to a dive has no claim left to make.
                        let isLastTouch =
                            match lastTouch with
                            | Some id -> id = pid
                            | None -> false

                        let available = (not profile.IsGK || team.Dive.IsNone) && not isLastTouch

                        if available then
                            let stature = BallFootContact.statureOf profile
                            let low = stature * float aerial.HeadBandLowRatio

                            let jump =
                                float aerial.JumpReachBase
                                + float aerial.JumpReachGain * float profile.JumpingReach / 100.0

                            let armReach =
                                if keeperInBox then
                                    float ctx.Ctx.Config.Keeper.ArmReach
                                else
                                    0.0

                            let high = stature + jump + armReach
                            let speed = runSpeed ctx profile
                            // A keeper takes the ball at arm's length and runs onto it facing the play; an outfielder has to
                            // turn and time a run, so only part of his sprint counts.
                            let reach = float aerial.HeadReach + armReach
                            let share = if keeperInBox then 1.0 else aerial.ClaimRunShare
                            let vx0 = float frame.VelX[slot]
                            let vy0 = float frame.VelY[slot]
                            let mutable i = firstZTick
                            let mutable hit = -1

                            while hit < 0 && i <= lastZTick do
                                let s = samples[i]
                                let z = s.Pz + radius

                                if z >= low && z <= high then
                                    let dx = s.Px - x0
                                    let dy = s.Py - y0

                                    if dx * dx + dy * dy <= contestRadiusSq then
                                        // His momentum carries him on while he turns, so the run is measured from where his
                                        // present velocity takes him: a player sprinting away from the flight was taken for one who
                                        // could stop and come back, and he met it 1 to 3 m off.
                                        let seconds = float i * invPerSecond
                                        let cx = s.Px - (x0 + vx0 * seconds)
                                        let cy = s.Py - (y0 + vy0 * seconds)
                                        let maxCorr = reach + share * coverable tau speed seconds

                                        if cx * cx + cy * cy <= maxCorr * maxCorr then
                                            hit <- i

                                i <- i + 1

                            if hit >= 0 then
                                found.Add
                                    { Side = side
                                      Slot = slot
                                      Tick = hit
                                      MeetX = samples[hit].Px
                                      MeetY = samples[hit].Py
                                      Keeper = keeperInBox }

            found

    /// The two earliest outfield candidates of each side, plus its keeper when he can reach the flight.
    /// Single-pass O(N) into thread-local scratch; preserves the exact tie-breaking order of stable sort by Tick.
    let private shortlist (candidates: ResizeArray<Candidate>) : ResizeArray<Candidate> =
        let out = scratch.Value.Shortlisted
        out.Clear()

        if candidates.Count = 0 then
            out
        else
            for side in MatchWorld.sides do
                let mutable firstIdx = -1
                let mutable secondIdx = -1
                let mutable keeperIdx = -1

                for i = 0 to candidates.Count - 1 do
                    let c = candidates[i]

                    if c.Side = side then
                        if c.Keeper then
                            if keeperIdx < 0 || c.Tick < candidates[keeperIdx].Tick then
                                keeperIdx <- i
                        else if firstIdx < 0 || c.Tick < candidates[firstIdx].Tick then
                            secondIdx <- firstIdx
                            firstIdx <- i
                        elif secondIdx < 0 || c.Tick < candidates[secondIdx].Tick then
                            secondIdx <- i

                if firstIdx >= 0 then
                    out.Add candidates[firstIdx]

                if secondIdx >= 0 then
                    out.Add candidates[secondIdx]

                if keeperIdx >= 0 then
                    out.Add candidates[keeperIdx]

            out

    /// Scores a contest. Each contender rolls the aerial rating plus noise and loses points for every tenth of a second
    /// he arrives after the first. A keeper whose hands pass their own roll wins against outfielders outright.
    let private contest
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (contenders: Candidate[])
        (earliestTick: int)
        : int * Rng =
        let aerial = ctx.Ctx.Config.Aerial
        let perSecond = float ctx.Clock.SubTicksPerSecond
        let mutable rng = rng
        let mutable best = 0
        let mutable bestSeconds = System.Double.PositiveInfinity

        // The ball goes to the head that meets it first. Each contender's meeting time is his run to the spot, his
        // jump's timing error, and what his body buys him there: a set defender in his own area is already under it,
        // a higher reach meets it sooner on its fall, and the stronger shoulder holds the line both want.
        for index = 0 to contenders.Length - 1 do
            let c = contenders[index]
            let profile = MatchWorld.profileOf ctx.Ctx c.Side c.Slot
            let arrival = float (c.Tick - earliestTick) / perSecond

            // A good header times his jump: the best mistime it by a tenth of the worst.
            let timingSigma =
                float aerial.JumpTimingError * (1.0 - 0.9 * float profile.Heading / 100.0)

            let struct (timing, next) = Rng.normal 0.0 timingSigma rng
            rng <- next

            let set =
                if inOwnBox c.Side c.MeetX c.MeetY then
                    float aerial.OwnBoxSetSeconds
                elif c.MeetX * float (MatchMath.ownGoalX c.Side) > 0.0 then
                    float aerial.OwnHalfSetSeconds
                else
                    0.0

            // The height his head reaches, stature and jump together, against an average man's 2.3 m: 30 cm higher
            // meets a falling ball the most time sooner.
            let headReach =
                BallFootContact.statureOf profile
                + float aerial.JumpReachBase
                + float aerial.JumpReachGain * float profile.JumpingReach / 100.0

            let reach =
                float aerial.ReachSecondsMax
                * MatchMath.clamp -1.0 1.0 ((headReach - 2.32) / 0.3)

            let strength = float aerial.StrengthSeconds * (float profile.Strength - 60.0) / 60.0

            let frame = (MatchWorld.team world c.Side).Frame
            let dx = c.MeetX - float frame.PosX[c.Slot]
            let dy = c.MeetY - float frame.PosY[c.Slot]

            let closing =
                (dx * float frame.VelX[c.Slot] + dy * float frame.VelY[c.Slot])
                / max 0.5 (sqrt (dx * dx + dy * dy))

            let runUp =
                float aerial.RunUpSeconds
                * MatchMath.clamp01 (closing / float aerial.RunUpFullPace)

            let meet = arrival + abs timing - set - reach - strength - runUp

            let seconds =
                if c.Keeper then
                    let struct (handsNoise, after) = Rng.normal 0.0 aerial.KeeperClaimNoise rng
                    rng <- after

                    let roll =
                        float profile.Handling * 0.5 + float profile.AerialReach * 0.5 + handsNoise

                    if roll >= aerial.KeeperClaimFloor then
                        arrival - 1000.0
                    else
                        meet
                else
                    meet

            if seconds < bestSeconds then
                best <- index
                bestSeconds <- seconds

        best, rng

    /// Velocity and arrival of a ball struck from a predicted sample, so the impulse is the one the flight will take.
    let private originOf (sample: AerialSample) : Vec3 =
        { X = sample.Px * 1.0<meter>
          Y = sample.Py * 1.0<meter>
          Z = sample.Pz * 1.0<meter> }

    let private requestStrike
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (pid: PlayerId)
        (sample: AerialSample)
        (contact: int<subtick>)
        (kind: StrikeKind)
        (velocity: LinearVelocity)
        (target: Vec2 option)
        (trajectory: TrajectoryIntent)
        (flightSeconds: float)
        (hands: bool)
        (aim: float)
        : unit =
        let impulse =
            BallPhysics.createImpulse
                pid
                (originOf sample)
                velocity
                zeroSpin
                target
                kind
                (SimTick.ofSubTicks contact)
                ExecutionContext.OpenPlay
            |> BallPhysics.withAim aim ctx.Ctx.Config.Actions.ShotVerticalErrorRatio

        let arrival =
            contact
            + int (round (flightSeconds * float ctx.Clock.SubTicksPerSecond)) * 1<subtick>

        BallFootContact.requestAerial ctx world buffer impulse trajectory (Some arrival) hands

    /// The header at goal. Aimed like a finisher's shot: the corner away from the keeper, with the error of a head.
    let private headAtGoal
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (side: ClubSide)
        (pid: PlayerId)
        (profile: PlayerProfile)
        (sample: AerialSample)
        (contact: int<subtick>)
        (meetX: float)
        (meetY: float)
        (contested: bool)
        : Rng =
        let cfg = ctx.Ctx.Config
        let aerial = cfg.Aerial
        let heading = float profile.Heading / 100.0
        let radius = float cfg.Ball.Radius
        let goalLineX = float (MatchMath.goalX side)
        let reach = max 0.01 (abs (goalLineX - meetX))
        let opponent = MatchWorld.team world (MatchWorld.oppOf side)

        let keeperY =
            match opponent.GoalkeeperSlot with
            | Some gk when MatchWorld.isActive opponent.Frame gk -> float (MatchWorld.posY opponent.Frame gk)
            | _ -> 0.0

        let corner = if keeperY > 0.0 then -1.0 else 1.0

        let innerEdge =
            float Pitch.GoalHalfWidth
            - radius
            - float cfg.Actions.ShotPostMargin * (1.0 - heading)

        let struct (placement, r1) = Rng.uniform 0.25 1.0 rng
        let struct (height, r2) = Rng.uniform 0.0 1.0 r1
        let intendedY = corner * placement * innerEdge

        let intendedZ =
            float aerial.HeaderAimHeightLow
            + (float aerial.HeaderAimHeightHigh - float aerial.HeaderAimHeightLow) * height

        let turn =
            let incoming = atan2 sample.Pvy sample.Pvx
            let outgoing = atan2 (intendedY - meetY) (goalLineX - meetX)
            abs (atan2 (sin (outgoing - incoming)) (cos (outgoing - incoming)))

        let errorSigma =
            (aerial.HeaderErrorBase + aerial.HeaderErrorSkill * (1.0 - heading))
            * (1.0 + aerial.HeaderTurnError * turn)
            * (if contested then 1.0 + aerial.HeaderContestError else 1.0)

        let aimY = intendedY
        let aimZ = max 0.0 intendedZ

        let incoming =
            sqrt (sample.Pvx * sample.Pvx + sample.Pvy * sample.Pvy + sample.Pvz * sample.Pvz)

        let speed =
            float aerial.HeaderSpeedBase
            + float aerial.HeaderSpeedHeading * heading
            + aerial.HeaderIncomingShare * incoming

        let target: Vec3 =
            { X = goalLineX * 1.0<meter>
              Y = aimY * 1.0<meter>
              Z = aimZ * 1.0<meter> }

        let launch =
            BallFlight.solve
                cfg.Ball
                (float (SimulationClock.dt ctx.Clock))
                (originOf sample)
                target
                (speed * 1.0<meterPerSecond>)
                zeroSpin

        let proximity = MatchMath.clamp01 (1.0 - reach / float aerial.HeaderShotRange)
        let xG = cfg.ExpectedValue.HeaderConversion * (0.5 + 0.5 * proximity)

        requestStrike
            ctx
            world
            buffer
            pid
            sample
            contact
            StrikeKind.Header
            launch.Velocity
            (Some
                { X = goalLineX * 1.0<meter>
                  Y = aimY * 1.0<meter> })
            (TrajectoryIntent.Struck(
                pid,
                speed * 1.0<meterPerSecond>,
                Vec2.create (meetX * 1.0<meter>) (meetY * 1.0<meter>),
                xG
            ))
            launch.Seconds
            false
            errorSigma

        r2

    /// A clearance sent away from the goal it defends, toward a wing, lofted over the players in front of the box.
    /// A keeper's punch is the same flight made by the hands.
    let private clearance
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (side: ClubSide)
        (pid: PlayerId)
        (sample: AerialSample)
        (contact: int<subtick>)
        (meetX: float)
        (meetY: float)
        (kind: StrikeKind)
        (hands: bool)
        (contested: bool)
        : Rng =
        let cfg = ctx.Ctx.Config
        let aerial = cfg.Aerial
        let dir = MatchMath.goalDirection side

        let struct (distance, r1) =
            Rng.uniform (float aerial.ClearanceMinDistance) (float aerial.ClearanceMaxDistance) rng

        let struct (arrival, r2) =
            Rng.uniform (float aerial.ClearanceArrivalMin) (float aerial.ClearanceArrivalMax) r1

        let struct (speed, r3) =
            Rng.uniform (float aerial.ClearanceSpeedMin) (float aerial.ClearanceSpeedMax) r2

        let limitX = float Pitch.HalfLength - 1.0
        let limitY = float Pitch.HalfWidth - 1.0
        // Toward the wing the ball is already travelling to: sent back to the one it came from it has to be turned
        // almost right round off the forehead, and it went behind for a corner twice as often as in top flights.
        let shift = if sample.Pvy >= 0.0 then 1.0 else -1.0
        let targetX = MatchMath.clamp (-limitX) limitX (meetX + dir * distance)

        let targetY =
            MatchMath.clamp (-limitY) limitY (meetY + shift * float aerial.ClearanceLateralShift)

        let struct (targetX, targetY) =
            if hands || not contested then
                struct (targetX, targetY)
            else
                ClearanceAim.orBehind cfg.Actions side meetX meetY targetX targetY sample.Pvx sample.Pvy

        // A head has the error of a header, larger the further the ball is turned from the line it came in on and
        // with a rival at his shoulder; a keeper's punch meets the ball square with both fists and keeps the aim.
        let targetX, targetY, r4 =
            if hands then
                targetX, targetY, r3
            else
                let heading =
                    match MatchWorld.slotOf ctx.Ctx side pid with
                    | ValueSome slot -> float (MatchWorld.profileOf ctx.Ctx side slot).Heading / 100.0
                    | ValueNone -> 0.5

                ClearanceAim.skew
                    meetX
                    meetY
                    targetX
                    targetY
                    sample.Pvx
                    sample.Pvy
                    ((aerial.ClearanceErrorBase + aerial.HeaderErrorSkill * (1.0 - heading))
                     * (if contested then 1.0 + aerial.HeaderContestError else 1.0))
                    aerial.ClearanceTurnError
                    r3

        let target: Vec3 =
            { X = targetX * 1.0<meter>
              Y = targetY * 1.0<meter>
              Z = arrival * 1.0<meter> }

        let launch =
            BallFlight.solve
                cfg.Ball
                (float (SimulationClock.dt ctx.Clock))
                (originOf sample)
                target
                (speed * 1.0<meterPerSecond>)
                zeroSpin

        requestStrike
            ctx
            world
            buffer
            pid
            sample
            contact
            kind
            launch.Velocity
            (Some
                { X = targetX * 1.0<meter>
                  Y = targetY * 1.0<meter> })
            TrajectoryIntent.Cleared
            launch.Seconds
            hands
            0.0

        r4

    /// A header to the least-marked team-mate 6-18 m ahead of the ball, struck ground-high so he can take it on the
    /// ground; with no one there the header is flicked on toward the goal being attacked.
    let private headPass
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (side: ClubSide)
        (slot: int)
        (pid: PlayerId)
        (sample: AerialSample)
        (contact: int<subtick>)
        (meetX: float)
        (meetY: float)
        : Rng =
        let cfg = ctx.Ctx.Config
        let aerial = cfg.Aerial
        let dir = MatchMath.goalDirection side
        let team = MatchWorld.team world side
        let frame = team.Frame
        let minimum = float aerial.HeaderPassMinDistance
        let maximum = float aerial.HeaderPassMaxDistance
        let goalLineX = float (MatchMath.goalX side)
        let knockDown = float aerial.KnockDownDistance

        // In the box the header that is not a shot is laid off to a man arriving from any side; further out it is
        // played on toward goal.
        let inBox =
            abs (goalLineX - meetX) <= float Pitch.PenaltyAreaDepth
            && abs meetY <= float Pitch.PenaltyAreaHalfWidth

        let ideal = if inBox then knockDown else 0.5 * (minimum + maximum)
        let mutable best = -1
        let mutable bestScore = System.Double.MaxValue

        let gkSlot =
            match team.GoalkeeperSlot with
            | Some gk -> gk
            | None -> -1

        for other in MatchWorld.activeSlots frame do
            if other <> slot && other <> gkSlot then
                let px = float frame.PosX[other]
                let py = float frame.PosY[other]
                let ahead = (px - meetX) * dir
                let dmx = px - meetX
                let dmy = py - meetY
                let away = sqrt (dmx * dmx + dmy * dmy)

                let within =
                    if inBox then
                        away <= maximum
                    else
                        ahead >= minimum && ahead <= maximum

                if within then
                    let marked =
                        MatchWorld.opponentsNear world side (px * 1.0<meter>) (py * 1.0<meter>) 4.0

                    let score = float marked * 10.0 + abs (away - ideal)

                    if score < bestScore then
                        best <- other
                        bestScore <- score

        let struct (speed, r1) =
            Rng.uniform (float aerial.HeaderPassSpeedMin) (float aerial.HeaderPassSpeedMax) rng

        if best >= 0 then
            let px = float frame.PosX[best]
            let py = float frame.PosY[best]
            let receiver = team.RosterIds[best]

            let target: Vec3 =
                { X = px * 1.0<meter>
                  Y = py * 1.0<meter>
                  Z = 0.0<meter> }

            let launch =
                BallFlight.solve
                    cfg.Ball
                    (float (SimulationClock.dt ctx.Clock))
                    (originOf sample)
                    target
                    (speed * 1.0<meterPerSecond>)
                    zeroSpin

            requestStrike
                ctx
                world
                buffer
                pid
                sample
                contact
                StrikeKind.Header
                launch.Velocity
                (Some
                    { X = px * 1.0<meter>
                      Y = py * 1.0<meter> })
                (TrajectoryIntent.Aimed(pid, receiver, 0.5))
                launch.Seconds
                false
                0.0
        else
            let targetX, targetY, targetZ =
                if inBox then
                    let spotX = goalLineX - dir * float Pitch.PenaltySpotDistance
                    let dx = spotX - meetX
                    let dy = -meetY
                    let d = max 0.01 (sqrt (dx * dx + dy * dy))
                    let step = min d knockDown
                    meetX + dx / d * step, meetY + dy / d * step, 0.0<meter>
                else
                    MatchMath.clamp
                        (-float Pitch.HalfLength + 1.0)
                        (float Pitch.HalfLength - 1.0)
                        (meetX + dir * float aerial.FlickDistance),
                    meetY,
                    aerial.HeaderAimHeightLow

            let target: Vec3 =
                { X = targetX * 1.0<meter>
                  Y = targetY * 1.0<meter>
                  Z = targetZ }

            let launch =
                BallFlight.solve
                    cfg.Ball
                    (float (SimulationClock.dt ctx.Clock))
                    (originOf sample)
                    target
                    (if inBox then
                         aerial.KnockDownSpeed
                     else
                         speed * 1.0<meterPerSecond>)
                    zeroSpin

            requestStrike
                ctx
                world
                buffer
                pid
                sample
                contact
                StrikeKind.Header
                launch.Velocity
                (Some
                    { X = targetX * 1.0<meter>
                      Y = targetY * 1.0<meter> })
                TrajectoryIntent.Cleared
                launch.Seconds
                false
                0.0

        r1

    /// A keeper's catch holds the ball at the contact tick, as a keeper's held ball is held: the ball stops in his
    /// hands and GK.distribute releases it later. A shot caught this way is recorded as a saved shot.
    let private catchBall (world: World) (buffer: EventBuffer) (side: ClubSide) (slot: int) =
        let team = MatchWorld.team world side
        let pid = team.RosterIds[slot]
        let tick = world.State.Tick

        match world.State.Ball.Trajectory with
        | Some(TrajectoryIntent.Struck(shooter, speed, origin, xG)) ->
            buffer.Events.Add
                { Tick = tick
                  Data = EventData.Shot(shooter, ShotResult.OnTarget true, xG, speed, origin.X, origin.Y) }

            buffer.Events.Add
                { Tick = tick
                  Data = EventData.Save(pid, shooter) }
        // A cross taken out of the air changes hands as surely as a save does; without an event it never happened.
        | _ ->
            buffer.Events.Add
                { Tick = tick
                  Data = EventData.Possession(side, pid) }

        MatchWorld.updateBall world (fun ball ->
            { ball with
                Control = BallControl.Controlled(side, pid)
                Trajectory = None
                ArrivalGate = None
                PendingStrike = None
                FootMotion = None
                Impulse = None
                LastTouch = Some pid
                LastStrike = None
                StationarySince = None
                GKHoldSince = Some tick
                Spin =
                    { X = 0.0<radianPerSecond>
                      Y = 0.0<radianPerSecond>
                      Z = 0.0<radianPerSecond> }
                PreviousPosition = ValueNone
                Position =
                    { ball.Position with
                        Vx = 0.0<meterPerSecond>
                        Vy = 0.0<meterPerSecond>
                        Vz = 0.0<meterPerSecond> } })

        world.AerialClaim <- ValueNone

    /// Runs what a standing claim still owes this tick: the movers keep running to the meeting point, the claimant
    /// jumps when his leap has to start, and a keeper's catch happens at contact if his hands still reach the ball.
    let private maintain (ctx: SystemContext) (world: World) (buffer: EventBuffer) (claim: AerialClaim) : unit =
        let tick = world.State.Tick
        let perSecond = float ctx.Clock.SubTicksPerSecond
        let remaining = max 0.1 (float (claim.Contact - tick) / perSecond)

        for index = 0 to claim.Movers.Length - 1 do
            let struct (side, slot) = claim.Movers[index]
            let frame = (MatchWorld.team world side).Frame

            if MatchWorld.isActive frame slot then
                let profile = MatchWorld.profileOf ctx.Ctx side slot
                let dx = float claim.MeetX - float frame.PosX[slot]
                let dy = float claim.MeetY - float frame.PosY[slot]
                let distance = sqrt (dx * dx + dy * dy)

                if distance > 0.05 then
                    // The claimant leaves the ground before contact and flies on at his take-off velocity, so he runs
                    // at the pace that reaches the meeting point exactly at contact: arriving early at a sprint carried
                    // 44 % of claimed headers a metre or more past the ball. A rival who does not jump only has to be
                    // there, and body acceleration lags the target speed, so he aims to arrive in half the time left.
                    let claimant = side = claim.ClaimSide && slot = claim.ClaimSlot

                    let pace =
                        if claimant then
                            distance / remaining
                        else
                            2.0 * distance / remaining

                    let wanted = min (runSpeed ctx profile) pace
                    frame.TargetVelX[slot] <- float32 (dx / distance * wanted)
                    frame.TargetVelY[slot] <- float32 (dy / distance * wanted)
                else
                    frame.TargetVelX[slot] <- 0.0f
                    frame.TargetVelY[slot] <- 0.0f

        let mutable claim = claim

        match claim.Foul with
        | ValueSome(struct (offender, severity)) when tick >= claim.Contact ->
            buffer.Events.Add
                { Tick = tick
                  Data =
                    EventData.Foul(offender, claim.Claimant, severity, CardDecision.NoCard, (claim.MeetX, claim.MeetY)) }

            claim <- { claim with Foul = ValueNone }
            world.AerialClaim <- ValueSome claim
        | _ -> ()

        match claim.JumpAt with
        | ValueSome at when tick >= at ->
            (MatchWorld.team world claim.ClaimSide).Frame.JumpRequested[ claim.ClaimSlot ] <- true
            claim <- { claim with JumpAt = ValueNone }
            world.AerialClaim <- ValueSome claim
        | _ -> ()

        if claim.Catches && tick >= claim.Contact then
            if BallFootContact.aerialReachable ctx.Ctx world claim.ClaimSide claim.ClaimSlot true then
                catchBall world buffer claim.ClaimSide claim.ClaimSlot
            else
                world.AerialClaim <- ValueNone

    /// Settles the contest among the shortlisted candidates and records the claim it produces.
    let private resolveContest
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (flight: ActionId)
        (samples: System.ArraySegment<AerialSample>)
        (shortlisted: ResizeArray<Candidate>)
        (earliestTick: int)
        (window: int)
        : Rng =
        let aerial = ctx.Ctx.Config.Aerial
        let perSecond = float ctx.Clock.SubTicksPerSecond
        let limit = earliestTick + window

        let contenders =
            let mutable n = 0

            for i = 0 to shortlisted.Count - 1 do
                if shortlisted[i].Tick <= limit then
                    n <- n + 1

            let arr = Array.zeroCreate<Candidate> n
            let mutable w = 0

            for i = 0 to shortlisted.Count - 1 do
                let c = shortlisted[i]

                if c.Tick <= limit then
                    arr[w] <- c
                    w <- w + 1

            arr

        let mutable hasHome = false
        let mutable hasAway = false

        for i = 0 to contenders.Length - 1 do
            if contenders[i].Side = ClubSide.Home then
                hasHome <- true
            else
                hasAway <- true

        let contested = hasHome && hasAway

        let winnerIndex, rng' =
            if contested then
                contest ctx rng world contenders earliestTick
            else
                let mutable first = 0

                for index = 1 to contenders.Length - 1 do
                    if contenders[index].Tick < contenders[first].Tick then
                        first <- index

                first, rng

        let winner = contenders[winnerIndex]
        let team = MatchWorld.team world winner.Side
        let pid = team.RosterIds[winner.Slot]
        let tick = world.State.Tick

        let mutable foul = ValueNone
        let mutable rng' = rng'

        if contested then
            for index = 0 to contenders.Length - 1 do
                if index <> winnerIndex then
                    let c = contenders[index]
                    let loser = (MatchWorld.team world c.Side).RosterIds[c.Slot]

                    buffer.Events.Add
                        { Tick = tick
                          Data = EventData.AerialDuel(pid, loser) }

                    // Only a rival goes through the winner's back; a keeper's claim is his own to make.
                    if c.Side <> winner.Side && not c.Keeper && foul.IsNone then
                        let aggression =
                            float (MatchWorld.profileOf ctx.Ctx c.Side c.Slot).Aggression / 100.0

                        let chance = aerial.AerialFoulChance * (0.5 + aggression)
                        let struct (draw, next) = Rng.uniform 0.0 1.0 rng'
                        rng' <- next

                        if draw < chance then
                            let severity =
                                if draw < chance * aerial.AerialFoulRecklessShare then
                                    FoulSeverity.YellowWorthy
                                else
                                    FoulSeverity.Tactical

                            foul <- ValueSome(struct (loser, severity))

        let contact = tick + winner.Tick * 1<subtick>
        let sample = samples[winner.Tick]
        let profile = MatchWorld.profileOf ctx.Ctx winner.Side winner.Slot
        let stature = BallFootContact.statureOf profile
        let centre = sample.Pz + float world.State.Ball.Radius

        // A header above his standing reach is only possible with his feet off the ground, so the leap has to
        // start early enough for the body to be rising when the head meets the ball.
        let rise =
            float ctx.Ctx.Config.Movement.JumpSpeed / float ctx.Ctx.Config.Ball.Gravity

        let riseTicks = int (round (rise * perSecond)) * 1<subtick>

        let jumpAt =
            if centre > stature * float aerial.JumpCommitRatio then
                ValueSome(max tick (contact - riseTicks))
            else
                ValueNone

        let meetX = winner.MeetX
        let meetY = winner.MeetY

        let movers =
            Array.init shortlisted.Count (fun i -> let c = shortlisted[i] in struct (c.Side, c.Slot))

        let claimOf (catches: bool) : AerialClaim =
            { Flight = flight
              Claimant = pid
              ClaimSide = winner.Side
              ClaimSlot = winner.Slot
              Contact = contact
              MeetX = meetX * 1.0<meter>
              MeetY = meetY * 1.0<meter>
              Catches = catches
              JumpAt = jumpAt
              Movers = movers
              Foul = foul }

        if winner.Keeper then
            let struct (draw, next) = Rng.uniform 0.0 1.0 rng'

            let chance =
                MatchMath.clamp01 (ctx.Ctx.Config.Aerial.KeeperCatchChance * (0.5 + float profile.Handling / 100.0))

            if draw < chance then
                world.AerialClaim <- ValueSome(claimOf true)
                next
            else
                let after =
                    clearance
                        ctx
                        next
                        world
                        buffer
                        winner.Side
                        pid
                        sample
                        contact
                        meetX
                        meetY
                        StrikeKind.Clearance
                        true
                        false

                world.AerialClaim <- ValueSome(claimOf false)
                after
        else
            let mutable rng = rng'

            let dir = MatchMath.goalDirection winner.Side
            let attacked = float (MatchMath.goalX winner.Side)
            let distanceToGoal = abs (attacked - meetX)

            if
                distanceToGoal <= float aerial.HeaderShotRange
                && abs meetY < float aerial.HeaderGoalVisibleY
            then
                rng <- headAtGoal ctx rng world buffer winner.Side pid profile sample contact meetX meetY contested
            elif meetX * dir <= 0.0 then
                rng <-
                    clearance
                        ctx
                        rng
                        world
                        buffer
                        winner.Side
                        pid
                        sample
                        contact
                        meetX
                        meetY
                        StrikeKind.Header
                        false
                        contested
            else
                rng <- headPass ctx rng world buffer winner.Side winner.Slot pid sample contact meetX meetY

            world.AerialClaim <- ValueSome(claimOf false)
            rng

    /// Where the flight first comes down through `high` and through `low` metres, and in how many seconds, each if it
    /// does within ReadHorizon. One integration answers both: the passer's side reads the lower point, everyone else
    /// the higher one. A `low` of zero is not looked for.
    /// Where the flight first comes down through `high` and through `low` metres, and in how many seconds, each if it
    /// does within ReadHorizon. Reuses the samples already integrated by `predict` on this same tick, continuing
    /// `BallDynamics.advance` only past `horizon` when the drop has not happened yet.
    let private dropPoints
        (ctx: SystemContext)
        (world: World)
        (flight: ActionId)
        (high: float)
        (low: float)
        : struct (struct (float * float * float) voption * struct (float * float * float) voption) =
        let aerial = ctx.Ctx.Config.Aerial
        let cfg = ctx.Ctx.Config.Ball
        let dt = float (SimulationClock.dt ctx.Clock)
        let now = world.State.Tick

        let limit =
            int (round (float aerial.ReadHorizon * float ctx.Clock.SubTicksPerSecond))

        let own = world.AerialCache
        let radius = float world.State.Ball.Radius
        let highBound = high - radius
        let lowBound = low - radius
        let wantLow = low > 0.0
        let stopCutoff = float cfg.StopSpeedCutoff
        let mutable throughHigh = ValueNone
        let mutable throughLow = ValueNone
        let mutable i = 1
        let mutable settled = false

        // Reuse the samples already integrated by predict() earlier in this exact tick.
        let mutable state: BallDynamics.Motion =
            if
                own.HasEndMotion
                && own.CachedFlight = flight
                && own.CachedTick = now
                && own.CachedValidCount > 0
            then
                let samples =
                    System.ArraySegment(own.Samples, own.Offset, own.Samples.Length - own.Offset)

                let preLimit = min limit (own.CachedValidCount - 1)

                while (throughHigh.IsNone || (wantLow && throughLow.IsNone)) && i <= preLimit do
                    let s = samples[i]

                    if s.Pvz < 0.0 then
                        if throughHigh.IsNone && s.Pz <= highBound then
                            throughHigh <- ValueSome(struct (s.Px, s.Py, dt * float i))

                        if wantLow && throughLow.IsNone && s.Pz <= lowBound then
                            throughLow <- ValueSome(struct (s.Px, s.Py, dt * float i))

                    i <- i + 1

                settled <- own.CachedSettled

                { X = own.EndX
                  Y = own.EndY
                  Z = own.EndZ
                  Vx = own.EndVx
                  Vy = own.EndVy
                  Vz = own.EndVz
                  Wx = own.EndWx
                  Wy = own.EndWy
                  Wz = own.EndWz }
            else
                let m = BallDynamics.motionOf world.State.Ball
                settled <- m.Z <= 0.0 && abs m.Vz <= stopCutoff
                m

        if
            not settled
            && (throughHigh.IsNone || (wantLow && throughLow.IsNone))
            && i <= limit
        then
            let spinDecay = cfg.SpinDecay ** dt

            while not settled
                  && (throughHigh.IsNone || (wantLow && throughLow.IsNone))
                  && i <= limit do
                let sampleTick = now + i * 1<subtick>
                BallDynamics.advanceWithDecay cfg dt spinDecay sampleTick &state |> ignore

                if state.Vz < 0.0 then
                    if throughHigh.IsNone && state.Z <= highBound then
                        throughHigh <- ValueSome(struct (state.X, state.Y, dt * float i))

                    if wantLow && throughLow.IsNone && state.Z <= lowBound then
                        throughLow <- ValueSome(struct (state.X, state.Y, dt * float i))

                settled <- state.Z <= 0.0 && abs state.Vz <= stopCutoff
                i <- i + 1

        struct (throughHigh, throughLow)

    /// Both sides go for a high ball before it is close enough to claim: the player of each side who can get under
    /// it first runs to where it comes down, so the long ball is met, and contested, rather than left to bounce.
    /// The side a lofted open-play pass was played by goes to where it can take the ball down (claimFlight leaves it
    /// to them while no rival can contest it); the other side, and everyone on any other long ball, to where it can be
    /// headed.
    let private readFlight (ctx: SystemContext) (world: World) (impulse: BallImpulse) : unit =
        let aerial = ctx.Ctx.Config.Aerial

        let receiving =
            if
                impulse.StrikeKind = StrikeKind.Pass
                && impulse.ExecutionContext = ExecutionContext.OpenPlay
            then
                MatchWorld.sideOfPlayer ctx.Ctx impulse.ActorId
            else
                ValueNone

        // Where the passer dropped it for him: higher up, the steep fall met his head before his chest.
        let takeDownHeight =
            match receiving with
            | ValueSome _ -> float ctx.Ctx.Config.Actions.LoftedPassArrivalHeight
            | ValueNone -> 0.0

        // A cross is struck to come down to head height in the zone, so both sides attack the point where it does; the
        // long-ball read height sent them to a spot short of it and pulled set markers off the meeting point.
        let contestHeight =
            if impulse.StrikeKind = StrikeKind.Cross then
                float ctx.Ctx.Config.Actions.CrossArrivalHeight
            else
                float aerial.ReadHeight

        let struct (contestPoint, takeDownPoint) =
            dropPoints ctx world impulse.ActionId contestHeight takeDownHeight

        for side in MatchWorld.sides do
            match
                (if ValueOption.contains side receiving then
                     takeDownPoint
                 else
                     contestPoint)
            with
            | ValueNone -> ()
            | ValueSome(struct (dropX, dropY, seconds)) ->
                let contestRadius = float aerial.ContestRadius
                let contestRadiusSq = contestRadius * contestRadius

                let hasLastTouch, lastTouchId =
                    match world.State.Ball.LastTouch with
                    | Some id -> true, id
                    | None -> false, PlayerId 0

                let team = MatchWorld.team world side
                let frame = team.Frame
                let mutable best = -1
                let mutable bestTime = System.Double.MaxValue

                for slot in MatchWorld.activeSlots frame do
                    let profile = MatchWorld.profileOf ctx.Ctx side slot

                    if
                        not profile.IsGK
                        && not (hasLastTouch && lastTouchId = team.RosterIds[slot])
                        && frame.ContactState[slot].Status <> BodyContactStatus.BodyFalling
                    then
                        let ddx = dropX - float frame.PosX[slot]
                        let ddy = dropY - float frame.PosY[slot]
                        let dSq = ddx * ddx + ddy * ddy

                        if dSq <= contestRadiusSq then
                            let time = sqrt dSq / runSpeed ctx profile

                            if time < bestTime then
                                bestTime <- time
                                best <- slot

                if best >= 0 then
                    let profile = MatchWorld.profileOf ctx.Ctx side best
                    let dx = dropX - float frame.PosX[best]
                    let dy = dropY - float frame.PosY[best]
                    let distance = sqrt (dx * dx + dy * dy)

                    if distance > 0.05 then
                        // He times the run to arrive as it drops rather than sprinting to stand and wait.
                        let wanted = min (runSpeed ctx profile) (1.5 * distance / max 0.1 seconds)
                        frame.TargetVelX[best] <- float32 (dx / distance * wanted)
                        frame.TargetVelY[best] <- float32 (dy / distance * wanted)
                    else
                        frame.TargetVelX[best] <- 0.0f
                        frame.TargetVelY[best] <- 0.0f

    /// Settles the flight the ball is on: who meets it, when, and what he does with it.
    let private claimFlight
        (ctx: SystemContext)
        (rng: Rng)
        (world: World)
        (buffer: EventBuffer)
        (impulse: BallImpulse)
        : Rng =
        let aerial = ctx.Ctx.Config.Aerial
        let perSecond = float ctx.Clock.SubTicksPerSecond
        let horizon = int (round (float aerial.PredictionHorizon * perSecond))
        let earliest = int ctx.Ctx.Config.ContactAction.HeaderPreparation
        let struct (samples, sampleCount) = predict ctx world impulse.ActionId horizon
        let candidates = candidatesOf ctx world samples sampleCount earliest

        let window = int (round (float aerial.ContestWindow * perSecond))

        let shortlisted = shortlist candidates

        if shortlisted.Count = 0 then
            rng
        else
            let mutable earliestTick = shortlisted[0].Tick

            for i = 1 to shortlisted.Count - 1 do
                if shortlisted[i].Tick < earliestTick then
                    earliestTick <- shortlisted[i].Tick

            // A rival who reaches the flight just after the first claimant is only in view once the flight has come
            // within the horizon for him too. Claiming earlier would leave the contest to whoever was first in view.
            if earliestTick + window > horizon then
                rng
            else
                // With no rival able to contest it, a man lets the ball drop and takes it down: a pass from his own side
                // anywhere, since it was aimed at his foot, and any other ball outside the penalty areas, where nothing
                // hurries him. He heads it only once a rival can reach it. Before, a free man headed away or flicked on
                // every long ball he met, and a match had twice the headers of a real one.
                let takenDown =
                    let limit = earliestTick + window
                    let mutable alone = true
                    let mutable first = 0

                    for i = 1 to shortlisted.Count - 1 do
                        if shortlisted[i].Tick < shortlisted[first].Tick then
                            first <- i

                    let owner = shortlisted[first].Side

                    for i = 0 to shortlisted.Count - 1 do
                        if shortlisted[i].Tick <= limit && shortlisted[i].Side <> owner then
                            alone <- false

                    alone
                    && (abs shortlisted[first].MeetX < float Pitch.HalfLength - float Pitch.PenaltyAreaDepth
                        || (impulse.StrikeKind = StrikeKind.Pass
                            && impulse.ExecutionContext = ExecutionContext.OpenPlay
                            && MatchWorld.sideOfPlayer ctx.Ctx impulse.ActorId = ValueSome owner))

                if takenDown then
                    rng
                else
                    resolveContest ctx rng world buffer impulse.ActionId samples shortlisted earliestTick window

    let step: SystemStep =
        fun ctx rng world buffer ->
            let airborne =
                match world.State.Ball.Control with
                | BallControl.Airborne -> true
                | _ -> false

            match world.State.Ball.Impulse with
            | Some impulse when airborne && world.State.Flow = MatchFlow.Live ->
                let standing =
                    match world.AerialClaim with
                    | ValueSome claim when claim.Flight = impulse.ActionId -> ValueSome claim
                    | _ -> ValueNone

                match standing with
                | ValueSome claim ->
                    maintain ctx world buffer claim
                    rng
                | ValueNone ->
                    world.AerialClaim <- ValueNone
                    let rng = claimFlight ctx rng world buffer impulse

                    // Only a ball played long (a lofted pass, an open-play cross, a clearance, a long goal kick) is
                    // read and chased by both sides. A set-piece delivery has its own runs and marks to keep, and a
                    // loose header or a deflection in the box is a scramble, not a long ball two men line up under. A
                    // header outside the boxes is the second ball of a long one, and both sides go for it. Unread, a
                    // cross into the zone came down with nobody attacking it.
                    let read =
                        match impulse.StrikeKind with
                        | StrikeKind.Pass
                        | StrikeKind.Cross
                        | StrikeKind.Clearance
                        | StrikeKind.Restart SetPieceKind.GoalKick -> true
                        | StrikeKind.Header ->
                            let boxEdge = float Pitch.HalfLength - float Pitch.PenaltyAreaDepth
                            abs (float world.State.Ball.Position.X) < boxEdge
                        | _ -> false

                    if read && world.AerialClaim.IsNone then
                        readFlight ctx world impulse

                    rng
            | _ -> rng
