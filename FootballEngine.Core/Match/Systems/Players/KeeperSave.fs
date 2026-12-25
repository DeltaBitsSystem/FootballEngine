namespace FootballEngine.Core.Match

/// A keeper reads a strike after his reaction time, predicts where the ball will cross his plane with the same
/// integrator that then flies it, and commits his gloves there if a dive can get them there in time. Contact with
/// the gloves is resolved by ContactDynamics like any other surface, so saves, parries and goals all come from
/// geometry and timing rather than a save roll.
module KeeperSave =

    [<Struct>]
    type private Crossing =
        { X: float
          Y: float
          Z: float
          Seconds: float }

    let private maximumPredictionSeconds = 3.0

    /// First crossing by the ball centre of the upright plane through (atX, atY) facing (facingX, facingY), interpolated
    /// within the step.
    let private crossingAt (cfg: BallConfig) dt tick (ball: BallState) atX atY facingX facingY : Crossing voption =
        let radius = float ball.Radius
        let mutable state = BallDynamics.motionOf ball
        let mutable elapsed = 0.0
        let mutable result = ValueNone

        while result.IsNone && elapsed < maximumPredictionSeconds do
            let before = (state.X - atX) * facingX + (state.Y - atY) * facingY
            let startX = state.X
            let startY = state.Y
            let startZ = state.Z
            // Stepped in place: this predicts up to 3 s of flight per shot and built a ball per step.
            BallDynamics.advance cfg dt tick &state |> ignore
            let after = (state.X - atX) * facingX + (state.Y - atY) * facingY

            if before * after <= 0.0 && before <> after then
                let f = before / (before - after)

                result <-
                    ValueSome
                        { X = startX + (state.X - startX) * f
                          Y = startY + (state.Y - startY) * f
                          Z = startZ + (state.Z - startZ) * f + radius
                          Seconds = elapsed + f * dt }

            elapsed <- elapsed + dt

        result

    let private inOwnBox side x y =
        abs (x - float (MatchMath.ownGoalX side)) <= float Pitch.PenaltyAreaDepth
        && abs y <= float Pitch.PenaltyAreaHalfWidth

    /// What a keeper makes of the ball this tick. Kept apart from committing the dive so the decision can be
    /// inspected (balance diagnostics, tests) without drawing hand error or touching the world.
    type Assessment =
        | NotAShotAtHim
        | AlreadyCommitted
        | OutsideHisArea
        | StillReacting of remaining: float
        | NotCrossing
        | OutOfReach of required: float * reach: float * seconds: float
        | CanReach of
            slot: int *
            crossingX: float *
            crossingY: float *
            crossingZ: float *
            required: float *
            seconds: float

    /// A guess to the middle covers the ball while it is within arm's reach of his body; a dive to a side covers
    /// the ball that goes to that side.
    let private guessRight (armReach: float) (guess: PenaltyGuess) (crossingY: float) : bool =
        if guess.Y = 0.0 then
            abs crossingY <= armReach
        else
            sign crossingY = sign guess.Y

    /// Where he meets the shot. He goes square to its path, the shortest way to it, as long as that is in front of his
    /// goal line; otherwise, and for a penalty, along his line. Waiting for every ball along his line, a shot from the
    /// byline passed an arm's length in front of him and went in as often as one from in front of goal.
    let private meeting (cfg: BallConfig) dt tick (ball: BallState) side kx ky penalty : Crossing voption =
        let vx, vy = float ball.Position.Vx, float ball.Position.Vy
        let pace = sqrt (vx * vx + vy * vy)

        let alongLine () =
            crossingAt cfg dt tick ball kx ky 1.0 0.0

        if penalty || pace < 1e-6 then
            alongLine ()
        else
            match crossingAt cfg dt tick ball kx ky (vx / pace) (vy / pace) with
            | ValueSome crossing when
                (crossing.X - float (MatchMath.ownGoalX side)) * MatchMath.goalDirection side > float ball.Radius
                ->
                ValueSome crossing
            | _ -> alongLine ()

    /// When the ball that threatens his goal was last played: an opponent's shot, or any other ball nobody controls that
    /// runs between his posts. A team-mate's deliberate kick is not one for his hands (Law 12.2); that he meets with his
    /// body, as anyone would.
    let private threatSince (ctx: SystemContext) (world: World) (side: ClubSide) : int<subtick> voption =
        let ball = world.State.Ball

        match ball.Trajectory, ball.Impulse with
        | Some(TrajectoryIntent.Struck(shooter, _, _, _)), Some impulse ->
            if MatchWorld.sideOfPlayer ctx.Ctx shooter = ValueSome(MatchWorld.oppOf side) then
                ValueSome(SimTick.value impulse.ContactTick)
            else
                ValueNone
        | _, impulse ->
            let loose =
                match ball.Control with
                | BallControl.Free
                | BallControl.Airborne
                | BallControl.Contesting _ -> true
                | BallControl.Receiving _
                | BallControl.Controlled _ -> false

            // A flight somebody is about to meet in the air is settled there.
            let claimed =
                match world.AerialClaim with
                | ValueSome claim -> claim.Contact >= world.State.Tick
                | ValueNone -> false

            if
                loose
                && not claimed
                && MatchMath.runsAtOwnGoal side Pitch.PenaltyAreaDepth ball.Radius ball.Position
            then
                match impulse with
                | Some strike when
                    ball.LastTouch = Some strike.ActorId
                    && strike.StrikeKind <> StrikeKind.Header
                    && MatchWorld.sideOfPlayer ctx.Ctx strike.ActorId = ValueSome side
                    ->
                    ValueNone
                | Some strike -> ValueSome(max ball.HeldSince (SimTick.value strike.ContactTick))
                | None -> ValueSome ball.HeldSince
            else
                ValueNone

    let assess (ctx: SystemContext) (world: World) (side: ClubSide) : Assessment =
        let team = MatchWorld.team world side
        let cfg = ctx.Ctx.Config.Keeper
        let ball = world.State.Ball

        // A penalty keeper's guess applies only while the kick from the spot is in flight; the guess is set at the
        // order and ends with the kick (see react).
        let penaltyKick =
            match ball.Impulse, team.PenaltyGuess with
            | Some impulse, ValueSome guess when
                impulse.ExecutionContext = ExecutionContext.SetPiece SetPieceKind.Penalty
                ->
                ValueSome guess
            | _ -> ValueNone

        let penaltyWrongSideReach = ctx.Ctx.Config.SetPiece.PenaltyWrongSideReach

        match team.Dive, team.GoalkeeperSlot, threatSince ctx world side with
        | ValueSome _, _, _ -> AlreadyCommitted
        | ValueNone, Some slot, ValueSome since when MatchWorld.isActive team.Frame slot ->
            let frame = team.Frame
            let profile = MatchWorld.profileOf ctx.Ctx side slot
            let kx = float (MatchWorld.posX frame slot)
            let ky = float (MatchWorld.posY frame slot)
            let tick = world.State.Tick

            let reaction =
                float cfg.ReactionBase
                - float cfg.ReactionSkill * float profile.Anticipation / 100.0

            let sinceStrike = float (tick - since) / float ctx.Clock.SubTicksPerSecond

            let isShot =
                match ball.Trajectory with
                | Some(TrajectoryIntent.Struck _) -> true
                | _ -> false

            let lastMoment =
                float cfg.DiveSetup
                + float cfg.MaxDive
                  / (float cfg.DiveSpeed * (0.75 + 0.5 * float profile.Agility / 100.0))

            // Hands are only legal inside his own area; elsewhere he defends a shot with his body like anyone.
            if not (inOwnBox side kx ky) then
                OutsideHisArea
            else
                match
                    meeting
                        ctx.Ctx.Config.Ball
                        (float (SimulationClock.dt ctx.Clock))
                        tick
                        ball
                        side
                        kx
                        ky
                        penaltyKick.IsSome
                with
                | ValueNone when sinceStrike < reaction -> StillReacting(reaction - sinceStrike)
                | ValueNone -> NotCrossing
                // Going down early for a cross left him unable to come and claim it, so he waits for anything but a shot
                // until it is a full dive away.
                | ValueSome crossing when not isShot && crossing.Seconds > lastMoment ->
                    StillReacting(crossing.Seconds - lastMoment)
                | ValueSome crossing ->
                    let stature =
                        if profile.Morphology.Height > 0.0f then
                            float profile.Morphology.Height
                        else
                            1.88

                    let lateral =
                        sqrt ((crossing.X - kx) * (crossing.X - kx) + (crossing.Y - ky) * (crossing.Y - ky))

                    // Between the ground and the top of his head the keeper meets a ball with whatever part of him
                    // is at that height, so only the sideways distance counts; above his head he must stretch up too.
                    let over = max 0.0 (crossing.Z - (float frame.PosZ[slot] + stature))
                    let required = sqrt (lateral * lateral + over * over)

                    // A ball into his body is stopped by the body itself: no reaction is needed to be in the way.
                    if lateral <= float cfg.BodyBlockHalfWidth && over = 0.0 && penaltyKick.IsNone then
                        CanReach(slot, crossing.X, crossing.Y, crossing.Z, required, crossing.Seconds)
                    elif sinceStrike < reaction && penaltyKick.IsNone then
                        StillReacting(reaction - sinceStrike)
                    else
                        // A penalty keeper who committed to the side the kick goes to is already there (no reaction,
                        // no set-up); one who committed the other way only reaches what is beside his body.
                        let guessedRight, guessedWrong =
                            match penaltyKick with
                            | ValueSome guess ->
                                let right = guessRight (float cfg.ArmReach) guess crossing.Y
                                right, not right
                            | ValueNone -> false, false

                        if not guessedRight && sinceStrike < reaction then
                            StillReacting(reaction - sinceStrike)
                        else
                            // He is a stride nearer than where he stood, so his hands have less far to go and stray less.
                            let required =
                                if guessedRight then
                                    max 0.0 (required - float ctx.Ctx.Config.SetPiece.PenaltyEarlyStride)
                                else
                                    required

                            let agility = float profile.Agility / 100.0
                            let setup = if guessedRight then 0.0 else float cfg.DiveSetup

                            let speed = float cfg.DiveSpeed * (0.75 + 0.5 * agility)
                            let time = max 0.0 (crossing.Seconds - setup)
                            let full = float cfg.MaxDive / speed

                            // Whatever time a full dive leaves over goes into the steps before it.
                            let dive =
                                if time <= full then
                                    speed * time
                                else
                                    float cfg.MaxDive + float cfg.StepSpeed * (time - full)

                            let reach =
                                if guessedWrong then
                                    float cfg.ArmReach * float penaltyWrongSideReach
                                else
                                    float cfg.ArmReach + dive

                            if required > reach then
                                OutOfReach(required, reach, crossing.Seconds)
                            else
                                CanReach(slot, crossing.X, crossing.Y, crossing.Z, required, crossing.Seconds)
        | _ -> NotAShotAtHim

    let private react (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) (side: ClubSide) : Rng =
        let team = MatchWorld.team world side
        let tick = world.State.Tick
        let cfg = ctx.Ctx.Config.Keeper

        match team.Dive with
        | ValueSome dive when tick > dive.ContactAt + cfg.HandWindow -> team.Dive <- ValueNone
        | _ -> ()

        // The guess lasts from the order until the kick it was made for has been struck and has gone; a guess that
        // outlives its kick would bend a later shot.
        match team.PenaltyGuess, world.State.Ball.Trajectory with
        | ValueSome guess, Some(TrajectoryIntent.Struck _) -> guess.Struck <- true
        | ValueSome guess, _ when guess.Struck -> team.PenaltyGuess <- ValueNone
        | _ -> ()

        match assess ctx world side with
        | CanReach(slot, crossingX, crossingY, crossingZ, required, seconds) ->
            let profile = MatchWorld.profileOf ctx.Ctx side slot
            let perSecond = float ctx.Clock.SubTicksPerSecond

            let stretch =
                if cfg.MaxDive > 0.0<meter> then
                    MatchMath.clamp01 ((required - float cfg.ArmReach) / float cfg.MaxDive)
                else
                    0.0

            // The hands go where the push-off sends them: an error in its direction misplaces them in proportion to
            // how far they travel, so a full-stretch save is less precise than one beside him. A well-set keeper
            // pushes off truer.
            let spare =
                let speed = float cfg.DiveSpeed * (0.75 + 0.5 * float profile.Agility / 100.0)
                max 0.0 (seconds - float cfg.DiveSetup - max 0.0 (required - float cfg.ArmReach) / speed)

            let sigma =
                float cfg.PushOffError
                * required
                * (1.0 - 0.5 * float profile.Positioning / 100.0)
                * exp (-spare / float cfg.HandCorrection)

            let struct (errorY, rng1) = Rng.normal 0.0 sigma rng
            let struct (errorZ, rng2) = Rng.normal 0.0 sigma rng1
            let contactAt = tick + int (round (seconds * perSecond)) * 1<subtick>

            let hand: Vec3 =
                { X = crossingX * 1.0<meter>
                  Y = (crossingY + errorY) * 1.0<meter>
                  Z = max (float cfg.HandRadius) (crossingZ + errorZ) * 1.0<meter> }

            team.Dive <-
                ValueSome
                    { KeeperSlot = slot
                      CommittedAt = tick
                      ContactAt = contactAt
                      Hand = hand
                      Stretch = stretch }

            let commitAt = max tick contactAt

            let endsAt =
                commitAt + cfg.HandWindow + ctx.Ctx.Config.ContactAction.SlideGroundDuration

            let ballPos = world.State.Ball.Position

            // Publish the dive's glove target and timing for the viewer; motion evidence never feeds back into Core.
            world.Motion.Append
                { Sequence = 0UL
                  TaskId = 0x8000000000000000UL ||| world.Motion.NextSequence
                  Actor = profile.Id
                  Generation = team.Frame.ContactGeneration[slot]
                  Family = MotionFamily.Goalkeeper
                  Effector = MotionEffector.BothHands
                  Phase = MotionEvidencePhase.Prepared
                  OccurredAt = tick
                  AvailableAt = tick + 1<subtick>
                  StartedAt = tick
                  CommitAt = commitAt
                  EndsAt = endsAt
                  PredictedPoint = System.Numerics.Vector3(float32 hand.X, float32 hand.Y, float32 hand.Z)
                  ConfirmedPoint = ValueNone
                  BallCenter =
                    System.Numerics.Vector3(
                        float32 ballPos.X,
                        float32 ballPos.Y,
                        float32 (ballPos.Z + world.State.Ball.Radius)
                    )
                  IncomingVelocity = ValueNone
                  OutgoingVelocity = ValueNone }
            |> ignore

            buffer.Events.Add
                { Tick = tick
                  Data = EventData.KeeperDive(profile.Id, hand.X, hand.Y, hand.Z, contactAt) }

            rng2
        | _ -> rng

    /// A keeper who reaches the feet of a carrier in his area goes down on the ball. The chance is a rate per
    /// second while he is there, so a carrier who stays in reach longer is more likely to lose it.
    let private smother (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) (side: ClubSide) : Rng =
        let team = MatchWorld.team world side
        let cfg = ctx.Ctx.Config.Keeper
        let ball = world.State.Ball

        // A loose ball on the ground in his area is his to gather like a carrier's, but no carrier fights for it.
        let contest =
            match ball.Control with
            | BallControl.Controlled(carrierSide, carrier) when carrierSide <> side ->
                ValueSome(ValueSome(struct (carrierSide, carrier)))
            | BallControl.Free when
                let v = ball.Position

                sqrt (float v.Vx * float v.Vx + float v.Vy * float v.Vy) < float cfg.LooseBallGatherSpeed
                && ball.PendingStrike.IsNone
                ->
                ValueSome ValueNone
            | _ -> ValueNone

        match team.GoalkeeperSlot, contest with
        | Some slot, ValueSome carrierOpt when
            MatchWorld.isActive team.Frame slot
            && team.Dive.IsNone
            && float ball.Position.Z < 0.5
            ->
            let frame = team.Frame
            let kx = float (MatchWorld.posX frame slot)
            let ky = float (MatchWorld.posY frame slot)
            let dx = float ball.Position.X - kx
            let dy = float ball.Position.Y - ky

            if
                inOwnBox side kx ky
                && dx * dx + dy * dy <= float cfg.SmotherReach * float cfg.SmotherReach
            then
                let keeper = MatchWorld.profileOf ctx.Ctx side slot
                let distance = sqrt (dx * dx + dy * dy)

                // Going down on the ball is a race: his hands get there after the set-up and a dive over what his arms
                // do not already reach; an opponent's boot gets there at his own run. Whoever is first has it, so a
                // carrier who keeps the ball at his feet is never beaten to it, and one who pushes it ahead can be.
                let keeperSeconds =
                    if distance <= float cfg.ArmReach then
                        0.0
                    else
                        float cfg.DiveSetup
                        + (distance - float cfg.ArmReach)
                          / (float cfg.DiveSpeed * (0.75 + 0.5 * float keeper.Agility / 100.0))

                let opponentSeconds =
                    SpatialControl.fastestOutfieldArrival
                        ctx.Ctx.Config.Movement
                        (float ctx.Ctx.Config.Ball.FootReach)
                        (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                        -1
                        (float ball.Position.X)
                        (float ball.Position.Y)

                if keeperSeconds < opponentSeconds then
                    let tick = world.State.Tick
                    let pid = team.RosterIds[slot]

                    match carrierOpt with
                    | ValueSome(struct (_, carrier)) ->
                        buffer.Events.Add
                            { Tick = tick
                              Data = EventData.Tackle(pid, carrier) }
                    | ValueNone ->
                        // A shot he stopped with his legs or body is still live when he gathers the rebound; it is
                        // resolved here as a save, or the stop never reached the stats and the viewer.
                        match world.State.Ball.Trajectory with
                        | Some(TrajectoryIntent.Struck(shooter, speed, origin, xG)) when
                            MatchWorld.sideOfPlayer ctx.Ctx shooter = ValueSome(MatchWorld.oppOf side)
                            ->
                            buffer.Events.Add
                                { Tick = tick
                                  Data =
                                    EventData.Shot(shooter, ShotResult.OnTarget true, xG, speed, origin.X, origin.Y) }

                            buffer.Events.Add
                                { Tick = tick
                                  Data = EventData.Save(pid, shooter) }
                        | _ -> ()

                        buffer.Events.Add
                            { Tick = tick
                              Data = EventData.Possession(side, pid) }

                    MatchWorld.updateBall world (fun b ->
                        { b with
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
                            PreviousPosition = ValueNone
                            Position =
                                { b.Position with
                                    Vx = 0.0<meterPerSecond>
                                    Vy = 0.0<meterPerSecond>
                                    Vz = 0.0<meterPerSecond> } })

                rng
            else
                rng
        | _ -> rng

    let step: SystemStep =
        fun ctx rng world buffer ->
            let rng = react ctx rng world buffer ClubSide.Home
            let rng = react ctx rng world buffer ClubSide.Away
            let rng = smother ctx rng world buffer ClubSide.Home
            smother ctx rng world buffer ClubSide.Away
