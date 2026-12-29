namespace FootballEngine.Core.Match

open FootballEngine

/// Requests prepare a reachable effector; only its contact tick can change the ball's momentum.
module BallFootContact =
    let private vector (point: Vec3) =
        System.Numerics.Vector3(float32 point.X, float32 point.Y, float32 point.Z)

    let private ballVelocity (ball: BallState) =
        System.Numerics.Vector3(float32 ball.Position.Vx, float32 ball.Position.Vy, float32 ball.Position.Vz)

    let private generationOf (book: ParticipationBook) actor =
        let mutable generation = 0

        for index = 0 to book.Intervals.Count - 1 do
            if book.Intervals[index].PlayerId = actor then
                generation <- generation + 1

        generation

    /// Chooses the anatomical boot surface for a dribble carry touch from player facing, foot side and ball velocities.
    let chooseCarrySurface
        (foot: ContactFoot)
        (facing: float)
        (inVx: float)
        (inVy: float)
        (outVx: float)
        (outVy: float)
        : TouchSurface =
        let outSpeed = sqrt (outVx * outVx + outVy * outVy)
        let inSpeed = sqrt (inVx * inVx + inVy * inVy)

        if outSpeed < 1e-6 then
            if inSpeed > 1.8 then
                TouchSurface.Sole
            else
                TouchSurface.Inside
        else
            let fwd = cos facing * outVx + sin facing * outVy
            let left = -sin facing * outVx + cos facing * outVy
            // Positive when pushing toward the touching foot's outer edge (right for right foot, left for left foot).
            let outward = -StrikeTechnique.footSign foot * atan2 left fwd

            if fwd < -0.35 * outSpeed || (inSpeed > 2.2 && outSpeed < 1.1) then
                TouchSurface.Sole
            elif outward < -0.22 then
                TouchSurface.Inside
            elif outSpeed >= 5.2 && abs outward <= 0.14 then
                TouchSurface.Instep
            elif outSpeed >= 2.8 || outward > 0.14 then
                TouchSurface.Outside
            else
                TouchSurface.Inside

    /// Chooses the anatomical boot surface for a reception/first touch from ball height, facing and touch redirection.
    let chooseReceiveSurface
        (foot: ContactFoot)
        (facing: float)
        (ballZ: float)
        (inVx: float)
        (inVy: float)
        (outVx: float)
        (outVy: float)
        : TouchSurface =
        if ballZ > 0.30 then
            TouchSurface.VolleyInside
        else
            let inSpeed = sqrt (inVx * inVx + inVy * inVy)
            let outSpeed = sqrt (outVx * outVx + outVy * outVy)

            if inSpeed > 1.8 && outSpeed < 0.75 then
                TouchSurface.Sole
            elif outSpeed > 1.2 then
                let fwd = cos facing * outVx + sin facing * outVy
                let left = -sin facing * outVx + cos facing * outVy
                let outward = -StrikeTechnique.footSign foot * atan2 left fwd

                if outward > 0.30 then
                    TouchSurface.Outside
                else
                    TouchSurface.Inside
            else
                TouchSurface.Inside

    let private surfaceOf (motion: FootMotion) (hands: bool) (overrideSurface: TouchSurface) =
        match motion.Kind with
        | FootTouchKind.Kick(StrikeKind.Restart SetPieceKind.ThrowIn)
        | FootTouchKind.Kick StrikeKind.Header -> TouchSurface.Unspecified
        | FootTouchKind.Kick _ when hands -> TouchSurface.Unspecified
        | _ when overrideSurface <> TouchSurface.Unspecified -> overrideSurface
        | FootTouchKind.Kick _ ->
            let aerial = float motion.BallCenter.Z > 0.30

            match motion.Surface with
            | StrikeSurface.Instep ->
                if aerial then
                    TouchSurface.VolleyInstep
                else
                    TouchSurface.Instep
            | StrikeSurface.Outside ->
                if aerial then
                    TouchSurface.VolleyInside
                else
                    TouchSurface.Outside
            | StrikeSurface.Inside ->
                if aerial then
                    TouchSurface.VolleyInside
                else
                    TouchSurface.Inside
        | FootTouchKind.Receive ->
            if float motion.BallCenter.Z > 0.30 then
                TouchSurface.VolleyInside
            else
                TouchSurface.Inside
        | FootTouchKind.Carry ->
            match motion.Surface with
            | StrikeSurface.Instep -> TouchSurface.Instep
            | StrikeSurface.Outside -> TouchSurface.Outside
            | StrikeSurface.Inside -> TouchSurface.Inside

    let private publish
        (world: World)
        taskId
        phase
        (motion: FootMotion)
        (hands: bool)
        (surface: TouchSurface)
        predicted
        incoming
        outgoing
        =
        let generation =
            generationOf world.Home.Participation motion.Actor
            + generationOf world.Away.Participation motion.Actor

        let footEffector =
            if motion.Foot = ContactFoot.Left then
                MotionEffector.LeftFoot
            else
                MotionEffector.RightFoot

        // A throw is made by both hands, so its evidence names the throw family rather than a foot strike. A punch
        // is the same hands made by a keeper, and a header is struck by the head rather than the foot.
        let family, effector =
            match motion.Kind with
            | FootTouchKind.Kick(StrikeKind.Restart SetPieceKind.ThrowIn) ->
                MotionFamily.ThrowIn, MotionEffector.BothHands
            | FootTouchKind.Kick _ when hands -> MotionFamily.Goalkeeper, MotionEffector.BothHands
            | FootTouchKind.Kick StrikeKind.Header -> MotionFamily.Header, MotionEffector.Head
            | FootTouchKind.Kick _ -> MotionFamily.FootStrike, footEffector
            | FootTouchKind.Receive -> MotionFamily.Reception, footEffector
            | FootTouchKind.Carry -> MotionFamily.Dribble, footEffector

        world.Motion.Append
            { Sequence = 0UL
              TaskId = taskId
              Actor = motion.Actor
              Generation = generation
              Family = family
              Effector = effector
              Surface = surfaceOf motion hands surface
              Phase = phase
              OccurredAt = world.State.Tick
              AvailableAt = world.State.Tick + 1<subtick>
              StartedAt = motion.StartedAt
              CommitAt = motion.ContactAt
              EndsAt = motion.EndsAt
              PredictedPoint = predicted
              ConfirmedPoint =
                if phase = MotionEvidencePhase.Confirmed then
                    ValueSome(vector motion.Point)
                else
                    ValueNone
              BallCenter = vector motion.BallCenter
              IncomingVelocity = incoming
              OutgoingVelocity = outgoing }
        |> ignore

    // The animation chooses its strike before contact, so it needs the speed the ball is meant to leave with.
    let private intended (impulse: BallImpulse) =
        ValueSome(
            System.Numerics.Vector3(
                float32 impulse.LinearVelocity.X,
                float32 impulse.LinearVelocity.Y,
                float32 impulse.LinearVelocity.Z
            )
        )

    let private centre (ball: BallState) : Vec3 =
        { X = ball.Position.X
          Y = ball.Position.Y
          Z = ball.Position.Z + ball.Radius }

    let private point (cfg: BallConfig) (ball: BallState) vx vy : Vec3 =
        let speed = max 1e-10 (sqrt (vx * vx + vy * vy))

        { X = ball.Position.X - vx / speed * cfg.Radius
          Y = ball.Position.Y - vy / speed * cfg.Radius
          Z = ball.Position.Z + cfg.Radius }

    let reachable (ctx: MatchContext) (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        let ball = world.State.Ball.Position

        let dx, dy =
            float ball.X - float frame.PosX[slot], float ball.Y - float frame.PosY[slot]

        MatchWorld.isActiveSlot frame.Occupancy[slot]
        && dx * dx + dy * dy <= float ctx.Config.Ball.FootReach ** 2.0
        && abs (float ball.Z - float frame.PosZ[slot])
           <= float ctx.Config.Ball.FootContactHeight

    /// Whether a raised boot meets the ball's centre now: the foot's horizontal reach, up to the hip.
    let volleyReachable (ctx: MatchContext) (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        let ball = world.State.Ball.Position

        let dx, dy =
            float ball.X - float frame.PosX[slot], float ball.Y - float frame.PosY[slot]

        MatchWorld.isActiveSlot frame.Occupancy[slot]
        && dx * dx + dy * dy <= float ctx.Config.Ball.FootReach ** 2.0
        && float ball.Z - float frame.PosZ[slot]
           <= float ctx.Config.Ball.VolleyContactHeight

    /// A throw is caught and released by the hands, which reach the ball at the thrower's side; its height is his
    /// own hand height, so only the horizontal distance decides whether he can make it.
    let handsReachable (ctx: MatchContext) (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        let ball = world.State.Ball.Position

        let dx, dy =
            float ball.X - float frame.PosX[slot], float ball.Y - float frame.PosY[slot]

        MatchWorld.isActiveSlot frame.Occupancy[slot]
        && dx * dx + dy * dy <= float ctx.Config.Ball.FootReach ** 2.0

    let private zeroSpinOf: AngularVelocity =
        { Top = 0.0<radianPerSecond>
          Side = 0.0<radianPerSecond>
          Roll = 0.0<radianPerSecond> }

    let private ownsBall (world: World) side actor =
        match world.State.Ball.Control with
        | BallControl.Controlled(s, p)
        | BallControl.Receiving(s, p, _) -> s = side && p = actor
        | _ -> false

    /// The foot on the ball's side of the body, for touches that are not timed by the stride.
    let lateralFoot (world: World) side slot =
        let frame = (MatchWorld.team world side).Frame
        let facing = float frame.BodyFacing[slot]
        let ball = world.State.Ball.Position

        let lateral =
            -sin facing * (float ball.X - float frame.PosX[slot])
            + cos facing * (float ball.Y - float frame.PosY[slot])

        if lateral > 0.0 then
            ContactFoot.Left
        else
            ContactFoot.Right

    /// Retracts an announced carry touch that will not happen, so the viewer does not swing at a ball now elsewhere.
    let withdrawTouch (world: World) =
        match world.State.Ball.AnnouncedTouch with
        | ValueSome announced ->
            publish
                world
                announced.TaskId
                MotionEvidencePhase.Cancelled
                announced.Motion
                false
                TouchSurface.Unspecified
                (vector announced.Motion.Point)
                ValueNone
                ValueNone

            world.State.Ball.AnnouncedTouch <- ValueNone
        | ValueNone -> ()

    /// Publishes the next carry touch ahead of time; `point` is where the boot meets the ball's rear surface.
    let announceTouch (world: World) (motion: FootMotion) (surface: TouchSurface) =
        withdrawTouch world
        let taskId = world.Motion.NextSequence

        publish world taskId MotionEvidencePhase.Prepared motion false surface (vector motion.Point) ValueNone ValueNone

        world.State.Ball.AnnouncedTouch <- ValueSome { TaskId = taskId; Motion = motion }

    /// Contact point on the ball's rear surface for a ball centred at (x, y) leaving along (vx, vy).
    let rearPoint (cfg: BallConfig) (x: float) (y: float) (vx: float) (vy: float) : Vec3 =
        let speed = max 1e-10 (sqrt (vx * vx + vy * vy))

        { X = (x - vx / speed * float cfg.Radius) * 1.0<meter>
          Y = (y - vy / speed * float cfg.Radius) * 1.0<meter>
          Z = cfg.Radius }

    let emit tick (buffer: EventBuffer) (motion: FootMotion) =
        buffer.Events.Add
            { Tick = tick
              Data =
                EventData.FootContact(
                    motion.Actor,
                    motion.Foot,
                    motion.Kind,
                    motion.Point.X,
                    motion.Point.Y,
                    motion.Point.Z
                ) }

    /// A player's stature in metres. Profiles without a height fall back to a standard player's.
    let statureOf (profile: PlayerProfile) : float =
        if profile.Morphology.Height > 0.0f then
            float profile.Morphology.Height
        else
            1.80

    /// Heights (ball centre, metres above the ground) a player can meet with his head: from the chin up to a standing
    /// reach plus what a jump adds. A hand also reaches above the head by the keeper's arm reach.
    let aerialBand (ctx: MatchContext) (side: ClubSide) (slot: int) (hands: bool) : float * float =
        let profile = MatchWorld.profileOf ctx side slot
        let aerial = ctx.Config.Aerial
        let stature = statureOf profile

        let jump =
            float aerial.JumpReachBase
            + float aerial.JumpReachGain * float profile.JumpingReach / 100.0

        let armReach = if hands then float ctx.Config.Keeper.ArmReach else 0.0
        stature * aerial.HeadBandLowRatio, stature + jump + armReach

    /// Whether the claimant's head (or hands, for a punch) meets the ball's centre now.
    let aerialReachable (ctx: MatchContext) (world: World) side slot (hands: bool) : bool =
        let frame = (MatchWorld.team world side).Frame
        let ball = world.State.Ball.Position

        let dx, dy =
            float ball.X - float frame.PosX[slot], float ball.Y - float frame.PosY[slot]

        let low, high = aerialBand ctx side slot hands
        let height = float ball.Z + float world.State.Ball.Radius

        MatchWorld.isActiveSlot frame.Occupancy[slot]
        && dx * dx + dy * dy <= float ctx.Config.Aerial.HeadReach ** 2.0
        && height >= low
        && height <= high

    /// A header or a punch meets the ball in the air: its contact tick is the one the caller predicted from the
    /// flight, so the reach is checked there rather than now, and the head band replaces the boot's height band.
    /// The caller has already checked that the claimant can get there in time; contact checks the live reach.
    let requestAerial
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (impulse: BallImpulse)
        trajectory
        arrival
        (hands: bool)
        =
        let cancelled () =
            buffer.Events.Add
                { Tick = world.State.Tick
                  Data = EventData.FootStrikeCancelled impulse.ActorId }

        let contact = SimTick.value impulse.ContactTick

        match MatchWorld.sideOfPlayer ctx.Ctx impulse.ActorId with
        | ValueSome side ->
            match MatchWorld.slotOf ctx.Ctx side impulse.ActorId with
            | ValueSome slot when
                world.State.Ball.PendingStrike.IsNone
                && MatchWorld.isActiveSlot (MatchWorld.team world side).Frame.Occupancy[slot]
                && contact > world.State.Tick
                ->
                let cfg = ctx.Ctx.Config.Ball
                let low, high = aerialBand ctx.Ctx side slot hands
                let height = float impulse.Origin.Z + float cfg.Radius

                if height < low || height > high then
                    cancelled ()
                else
                    let motion =
                        { Actor = impulse.ActorId
                          // A head or a pair of hands has no foot; the field is only read for foot touches.
                          Foot = ContactFoot.Right
                          Kind = FootTouchKind.Kick impulse.StrikeKind
                          Surface = StrikeSurface.Inside
                          StartedAt = world.State.Tick + 1<subtick>
                          ContactAt = contact + 1<subtick>
                          EndsAt = contact + cfg.KickRecovery + 1<subtick>
                          Point =
                            { X = impulse.Origin.X
                              Y = impulse.Origin.Y
                              Z = impulse.Origin.Z + cfg.Radius }
                          BallCenter = centre world.State.Ball }

                    let pending =
                        { MotionTaskId = world.Motion.NextSequence
                          Impulse = impulse
                          Trajectory = trajectory
                          ArrivalGate = arrival
                          Side = side
                          Slot = slot
                          Hands = hands
                          Volley = false }

                    publish
                        world
                        pending.MotionTaskId
                        MotionEvidencePhase.Prepared
                        motion
                        hands
                        TouchSurface.Unspecified
                        (vector motion.Point)
                        ValueNone
                        (intended pending.Impulse)

                    MatchWorld.updateBall world (fun ball ->
                        { ball with
                            PendingStrike = Some pending
                            FootMotion = Some motion })

                    world.Observation.PrepareImpulse impulse.ActionId
            | _ -> cancelled ()
        | ValueNone -> cancelled ()

    /// A first-time strike out of a loose flight: like a header, its contact tick is the one the caller predicted, so
    /// the boot's reach is checked there, and only a ball the boot can rise to is taken this way.
    let requestVolley
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (impulse: BallImpulse)
        trajectory
        arrival
        =
        let cancelled () =
            buffer.Events.Add
                { Tick = world.State.Tick
                  Data = EventData.FootStrikeCancelled impulse.ActorId }

        let contact = SimTick.value impulse.ContactTick

        match MatchWorld.sideOfPlayer ctx.Ctx impulse.ActorId with
        | ValueSome side ->
            match MatchWorld.slotOf ctx.Ctx side impulse.ActorId with
            | ValueSome slot when
                world.State.Ball.PendingStrike.IsNone
                && MatchWorld.isActiveSlot (MatchWorld.team world side).Frame.Occupancy[slot]
                && contact > world.State.Tick
                && float impulse.Origin.Z <= float ctx.Ctx.Config.Ball.VolleyContactHeight
                ->
                let cfg = ctx.Ctx.Config.Ball
                let foot = lateralFoot world side slot

                let motion =
                    { Actor = impulse.ActorId
                      Foot = foot
                      Kind = FootTouchKind.Kick impulse.StrikeKind
                      Surface =
                        StrikeTechnique.choose
                            ctx.Ctx.Config.StrikeTechnique
                            impulse
                            foot
                            (float (MatchWorld.team world side).Frame.BodyFacing[slot])
                      StartedAt = world.State.Tick + 1<subtick>
                      ContactAt = contact + 1<subtick>
                      EndsAt = contact + cfg.KickRecovery + 1<subtick>
                      Point =
                        { X = impulse.Origin.X
                          Y = impulse.Origin.Y
                          Z = impulse.Origin.Z + cfg.Radius }
                      BallCenter = centre world.State.Ball }

                let pending =
                    { MotionTaskId = world.Motion.NextSequence
                      Impulse = impulse
                      Trajectory = trajectory
                      ArrivalGate = arrival
                      Side = side
                      Slot = slot
                      Hands = false
                      Volley = true }

                publish
                    world
                    pending.MotionTaskId
                    MotionEvidencePhase.Prepared
                    motion
                    pending.Hands
                    TouchSurface.Unspecified
                    (vector motion.Point)
                    ValueNone
                    (intended pending.Impulse)

                MatchWorld.updateBall world (fun ball ->
                    { ball with
                        PendingStrike = Some pending
                        FootMotion = Some motion })

                world.Observation.PrepareImpulse impulse.ActionId
            | _ -> cancelled ()
        | ValueNone -> cancelled ()

    let private requestGround
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        (impulse: BallImpulse)
        trajectory
        arrival
        =
        match impulse.StrikeKind, MatchWorld.sideOfPlayer ctx.Ctx impulse.ActorId with
        | StrikeKind.Restart SetPieceKind.ThrowIn, ValueSome side ->
            match MatchWorld.slotOf ctx.Ctx side impulse.ActorId with
            | ValueSome slot when world.State.Ball.PendingStrike.IsNone && handsReachable ctx.Ctx world side slot ->
                let cfg = ctx.Ctx.Config
                let perSecond = float ctx.Clock.SubTicksPerSecond

                let windup =
                    int (round (float cfg.SetPiece.ThrowInWindUpSeconds * perSecond)) * 1<subtick>

                let followThrough =
                    int (round (float cfg.SetPiece.ThrowInFollowThroughSeconds * perSecond))
                    * 1<subtick>

                let contact = world.State.Tick + windup

                let motion =
                    { Actor = impulse.ActorId
                      Foot = ContactFoot.Right
                      Kind = FootTouchKind.Kick impulse.StrikeKind
                      // Unused: a release skips foot technique, so no surface applies to it.
                      Surface = StrikeSurface.Inside
                      StartedAt = world.State.Tick + 1<subtick>
                      ContactAt = contact + 1<subtick>
                      EndsAt = contact + followThrough + 1<subtick>
                      Point = centre world.State.Ball
                      BallCenter = centre world.State.Ball }

                let pending =
                    { MotionTaskId = world.Motion.NextSequence
                      Impulse =
                        { impulse with
                            ContactTick = SimTick.ofSubTicks contact }
                      Trajectory = trajectory
                      ArrivalGate = arrival |> Option.map (fun gate -> gate + windup)
                      Side = side
                      Slot = slot
                      Hands = false
                      Volley = false }

                publish
                    world
                    pending.MotionTaskId
                    MotionEvidencePhase.Prepared
                    motion
                    pending.Hands
                    TouchSurface.Unspecified
                    (vector motion.Point)
                    ValueNone
                    (intended pending.Impulse)

                MatchWorld.updateBall world (fun ball ->
                    { ball with
                        PendingStrike = Some pending
                        FootMotion = Some motion })
            | _ ->
                buffer.Events.Add
                    { Tick = world.State.Tick
                      Data = EventData.FootStrikeCancelled impulse.ActorId }
        | _, ValueSome side ->
            match MatchWorld.slotOf ctx.Ctx side impulse.ActorId with
            | ValueSome slot when world.State.Ball.PendingStrike.IsNone && reachable ctx.Ctx world side slot ->
                withdrawTouch world
                let cfg = ctx.Ctx.Config.Ball
                let contact = world.State.Tick + cfg.KickWindup
                let foot = lateralFoot world side slot

                let motion =
                    { Actor = impulse.ActorId
                      Foot = foot
                      Kind = FootTouchKind.Kick impulse.StrikeKind
                      Surface =
                        StrikeTechnique.choose
                            ctx.Ctx.Config.StrikeTechnique
                            impulse
                            foot
                            (float (MatchWorld.team world side).Frame.BodyFacing[slot])
                      StartedAt = world.State.Tick + 1<subtick>
                      ContactAt = contact + 1<subtick>
                      EndsAt = contact + cfg.KickRecovery + 1<subtick>
                      Point =
                        point cfg world.State.Ball (float impulse.LinearVelocity.X) (float impulse.LinearVelocity.Y)
                      BallCenter = centre world.State.Ball }

                let pending =
                    { MotionTaskId = world.Motion.NextSequence
                      Impulse =
                        { impulse with
                            ContactTick = SimTick.ofSubTicks contact }
                      Trajectory = trajectory
                      ArrivalGate = arrival |> Option.map (fun gate -> gate + cfg.KickWindup)
                      Side = side
                      Slot = slot
                      Hands = false
                      Volley = false }

                publish
                    world
                    pending.MotionTaskId
                    MotionEvidencePhase.Prepared
                    motion
                    pending.Hands
                    TouchSurface.Unspecified
                    (vector motion.Point)
                    ValueNone
                    (intended pending.Impulse)

                MatchWorld.updateBall world (fun ball ->
                    { ball with
                        PendingStrike = Some pending
                        FootMotion = Some motion })

                world.Observation.PrepareImpulse impulse.ActionId
            | _ ->
                buffer.Events.Add
                    { Tick = world.State.Tick
                      Data = EventData.FootStrikeCancelled impulse.ActorId }
        | _ ->
            buffer.Events.Add
                { Tick = world.State.Tick
                  Data = EventData.FootStrikeCancelled impulse.ActorId }

    /// Every strike enters through here: a header is met in the air, anything else is struck from the ground.
    let request (ctx: SystemContext) (world: World) (buffer: EventBuffer) (impulse: BallImpulse) trajectory arrival =
        if impulse.StrikeKind = StrikeKind.Header then
            requestAerial ctx world buffer impulse trajectory arrival false
        else
            requestGround ctx world buffer impulse trajectory arrival

    let recordTouch
        (ctx: SystemContext)
        (world: World)
        (buffer: EventBuffer)
        side
        slot
        touchFoot
        kind
        (vx: float)
        (vy: float)
        (outgoingVz: float)
        =
        let actor = (MatchWorld.profileOf ctx.Ctx side slot).Id
        let cfg = ctx.Ctx.Config.Ball
        let facing = float (MatchWorld.team world side).Frame.BodyFacing[slot]
        let inVx = float world.State.Ball.Position.Vx
        let inVy = float world.State.Ball.Position.Vy
        let outVx = inVx + vx
        let outVy = inVy + vy

        let touchSurface =
            match kind with
            | FootTouchKind.Carry -> chooseCarrySurface touchFoot facing inVx inVy outVx outVy
            | FootTouchKind.Receive ->
                chooseReceiveSurface touchFoot facing (float world.State.Ball.Position.Z) inVx inVy outVx outVy
            | _ -> TouchSurface.Inside

        let strikeSurface =
            match touchSurface with
            | TouchSurface.Instep
            | TouchSurface.VolleyInstep -> StrikeSurface.Instep
            | TouchSurface.Outside -> StrikeSurface.Outside
            | _ -> StrikeSurface.Inside

        let motion =
            { Actor = actor
              Foot = touchFoot
              Kind = kind
              Surface = strikeSurface
              StartedAt = world.State.Tick
              ContactAt = world.State.Tick + 1<subtick>
              EndsAt = world.State.Tick + cfg.CarryTouchInterval + 1<subtick>
              // A carry pushes the ball on from behind, so the boot meets the rear of its new path; a reception
              // absorbs momentum and meets the face the impulse opposes.
              Point =
                match kind with
                | FootTouchKind.Carry ->
                    point
                        cfg
                        world.State.Ball
                        (float world.State.Ball.Position.Vx + vx)
                        (float world.State.Ball.Position.Vy + vy)
                | _ -> point cfg world.State.Ball vx vy
              BallCenter = centre world.State.Ball }

        // The touch that was announced confirms that task, meeting the ball on the face the swing was aimed at:
        // a boot already on its way strikes where it was sent, and the new direction comes from the push, not
        // from the boot circling the ball. Any other touch first retracts the announcement.
        let struct (taskId, motion) =
            match world.State.Ball.AnnouncedTouch with
            | ValueSome announced when
                announced.Motion.Actor = actor
                && announced.Motion.Foot = touchFoot
                && kind = FootTouchKind.Carry
                ->
                world.State.Ball.AnnouncedTouch <- ValueNone
                let aimed = announced.Motion

                let face: Vec3 =
                    { X = motion.BallCenter.X + (aimed.Point.X - aimed.BallCenter.X)
                      Y = motion.BallCenter.Y + (aimed.Point.Y - aimed.BallCenter.Y)
                      Z = motion.BallCenter.Z + (aimed.Point.Z - aimed.BallCenter.Z) }

                struct (announced.TaskId, { motion with Point = face })
            | _ ->
                withdrawTouch world
                struct (world.Motion.NextSequence, motion)

        let ball = world.State.Ball
        ball.FootMotion <- Some motion
        ball.LastTouch <- Some actor
        ball.LastStrike <- MatchWorld.touchStrike ball actor

        emit world.State.Tick buffer motion

        let incoming = ballVelocity world.State.Ball

        let outgoing =
            System.Numerics.Vector3(
                float32 (float world.State.Ball.Position.Vx + vx),
                float32 (float world.State.Ball.Position.Vy + vy),
                float32 outgoingVz
            )

        publish
            world
            taskId
            MotionEvidencePhase.Confirmed
            motion
            false
            touchSurface
            (vector motion.Point)
            (ValueSome incoming)
            (ValueSome outgoing)

    /// Re-leads the receiver at the moment of contact, since he kept moving during the wind-up. A ground pass is
    /// re-solved with the roll model for its new length, so its speed, arrival gate and target stay one solution;
    /// other aimed deliveries keep their solved speed and only turn toward the new lead.
    let private liveAimedTarget
        (ctx: SystemContext)
        (world: World)
        (pending: PendingFootStrike)
        (origin: Spatial)
        (impulse: BallImpulse)
        : Vec2 option * int<subtick> option * float option =
        let unchanged = impulse.IntendedTarget, pending.ArrivalGate, None

        match pending.Trajectory, impulse.ExecutionContext with
        // A cross is aimed at the delivery zone and the runner attacks it there; leading him again would put the
        // ball back where he stood, short of the zone, as every cross did before.
        | TrajectoryIntent.Aimed _, ExecutionContext.OpenPlay when impulse.StrikeKind = StrikeKind.Cross -> unchanged
        | TrajectoryIntent.Aimed(_, receiver, _), ExecutionContext.OpenPlay ->
            match MatchWorld.sideOfPlayer ctx.Ctx receiver with
            // A ball played into the space behind the line keeps its aim: the runner attacks the space, and leading
            // him from where he stands would put it back at his feet, where his marker is.
            | ValueSome side when
                impulse.IntendedTarget
                |> Option.exists (fun target ->
                    float (target.X - MatchWorld.offsideLine world side)
                    * MatchMath.goalDirection side > 0.0)
                ->
                unchanged
            | ValueSome side ->
                match MatchWorld.slotOf ctx.Ctx side receiver with
                | ValueSome slot ->
                    let frame = (MatchWorld.team world side).Frame
                    let cfg = ctx.Ctx.Config

                    let speed =
                        sqrt (float impulse.LinearVelocity.X ** 2.0 + float impulse.LinearVelocity.Y ** 2.0)

                    if MatchWorld.isActiveSlot frame.Occupancy[slot] && speed > 1e-8 then
                        let receiverX = float frame.PosX[slot]
                        let receiverY = float frame.PosY[slot]
                        let receiverVx = float frame.VelX[slot]
                        let receiverVy = float frame.VelY[slot]
                        // The lead must stay collectable on the pitch, as when the pass was planned.
                        let inset = float cfg.Positioning.TargetInset
                        let limitX = float Pitch.HalfLength - inset
                        let limitY = float Pitch.HalfWidth - inset
                        // A lofted pass keeps its solved flight and only turns toward the new lead.
                        let groundPass =
                            impulse.StrikeKind = StrikeKind.Pass
                            && impulse.LinearVelocity.Z <= 0.0<meterPerSecond>

                        let flight distance =
                            if groundPass then
                                let solved =
                                    BallAero.pass
                                        cfg.Ball
                                        (MatchWorld.passArrivalSpeed cfg world side)
                                        cfg.Actions.PassArrivalSpeedGain
                                        distance

                                solved.Seconds, solved.LaunchSpeed
                            else
                                distance / speed, speed

                        let distanceTo x y =
                            sqrt ((x - float origin.X) ** 2.0 + (y - float origin.Y) ** 2.0)

                        let mutable flightSeconds, launchSpeed = flight (distanceTo receiverX receiverY)
                        let mutable targetX = receiverX
                        let mutable targetY = receiverY

                        for _ in 1..6 do
                            targetX <- MatchMath.clamp -limitX limitX (receiverX + receiverVx * flightSeconds)
                            targetY <- MatchMath.clamp -limitY limitY (receiverY + receiverVy * flightSeconds)
                            let seconds, solvedSpeed = flight (distanceTo targetX targetY)
                            flightSeconds <- seconds
                            launchSpeed <- solvedSpeed

                        let target: Vec2 =
                            { X = targetX * 1.0<meter>
                              Y = targetY * 1.0<meter> }

                        let travelTicks =
                            max 1 (int (ceil (flightSeconds * float ctx.Clock.SubTicksPerSecond)))
                            * 1<subtick>

                        Some target,
                        Some(world.State.Tick + travelTicks),
                        (if groundPass then Some launchSpeed else None)
                    else
                        unchanged
                | ValueNone -> unchanged
            | ValueNone -> unchanged
        | _ -> unchanged

    let step: SystemStep =
        fun ctx rng world buffer ->
            let tick = world.State.Tick
            let mutable rng = rng

            // An announced touch is stale once its carrier no longer controls the ball or its moment has passed
            // without a touch; the carry system re-announces after the next real touch.
            match world.State.Ball.AnnouncedTouch with
            | ValueSome announced ->
                let controlled =
                    match world.State.Ball.Control with
                    | BallControl.Controlled(_, actor) -> actor = announced.Motion.Actor
                    | _ -> false

                if
                    not controlled
                    || tick > announced.Motion.ContactAt + ctx.Ctx.Config.Ball.CarryTouchInterval
                then
                    withdrawTouch world
            | ValueNone -> ()

            match world.State.Ball.PendingStrike, world.State.Ball.FootMotion with
            | Some pending, Some motion ->
                // An aerial strike is taken from the flight: the ball must not have been caught or taken by anyone. A body
                // that brushes the flight on the way in only deflects it, so the ball being loose is not a cancellation.
                let aerial = pending.Hands || pending.Impulse.StrikeKind = StrikeKind.Header

                let loose =
                    match world.State.Ball.Control with
                    | BallControl.Controlled _
                    | BallControl.Receiving _ -> false
                    | _ -> true

                let flowAllows =
                    match world.State.Flow with
                    | MatchFlow.Live when aerial || pending.Volley -> loose
                    | MatchFlow.Live -> ownsBall world pending.Side motion.Actor
                    | MatchFlow.Restart restart -> pending.Impulse.RestartId = Some restart.Id
                    | _ -> false

                let holds = MatchWorld.holdsThrow world.State.Ball

                // The head is only checked at contact: before it the claimant is still running to the flight.
                let inReach =
                    if aerial then
                        tick < SimTick.value pending.Impulse.ContactTick
                        || aerialReachable ctx.Ctx world pending.Side pending.Slot pending.Hands
                    elif pending.Volley then
                        tick < SimTick.value pending.Impulse.ContactTick
                        || volleyReachable ctx.Ctx world pending.Side pending.Slot
                    elif holds then
                        handsReachable ctx.Ctx world pending.Side pending.Slot
                    else
                        reachable ctx.Ctx world pending.Side pending.Slot

                if not flowAllows || not inReach then
                    publish
                        world
                        pending.MotionTaskId
                        MotionEvidencePhase.Cancelled
                        motion
                        pending.Hands
                        TouchSurface.Unspecified
                        (vector motion.Point)
                        ValueNone
                        ValueNone

                    world.Observation.CancelImpulse()

                    MatchWorld.updateBall world (fun ball ->
                        { ball with
                            PendingStrike = None
                            FootMotion = None })

                    buffer.Events.Add
                        { Tick = tick
                          Data = EventData.FootStrikeCancelled motion.Actor }
                elif tick >= SimTick.value pending.Impulse.ContactTick then
                    let incoming = ballVelocity world.State.Ball
                    let predicted = vector motion.Point
                    let old = pending.Impulse
                    let origin = world.State.Ball.Position

                    let intendedTarget, arrivalGate, solvedSpeed =
                        liveAimedTarget ctx world pending origin old

                    let speed =
                        solvedSpeed
                        |> Option.defaultValue (MatchMath.speedOf old.LinearVelocity.X old.LinearVelocity.Y)

                    let old =
                        { old with
                            IntendedTarget = intendedTarget }

                    let velocity =
                        match old.IntendedTarget with
                        | Some target ->
                            let dx, dy = float (target.X - origin.X), float (target.Y - origin.Y)
                            let distance = max 1e-10 (sqrt (dx * dx + dy * dy))

                            { old.LinearVelocity with
                                X = dx / distance * speed * 1.0<meterPerSecond>
                                Y = dy / distance * speed * 1.0<meterPerSecond> }
                        | None -> old.LinearVelocity

                    let impulse =
                        { old with
                            Origin =
                                { X = origin.X
                                  Y = origin.Y
                                  Z = origin.Z }
                            LinearVelocity = velocity }

                    // The boot meets the ball here: the swing that produces the wanted ball is solved and then executed
                    // with the kicker's technique, pressure and balance, and the collision decides what leaves. A
                    // throw leaves the hands and a keeper's catch-and-throw is made by them, so only the release decides.
                    let struct (impulse, contactPoint) =
                        if holds then
                            struct ({ impulse with
                                        AngularVelocity = zeroSpinOf },
                                    motion.Point)
                        elif pending.Hands then
                            struct ({ impulse with
                                        AngularVelocity = zeroSpinOf },
                                    centre world.State.Ball)
                        else
                            let struct (leaves, point, advanced) =
                                StrikeTechnique.strike
                                    ctx.Ctx
                                    world
                                    pending.Side
                                    pending.Slot
                                    motion.Foot
                                    motion.Surface
                                    impulse
                                    rng

                            rng <- advanced
                            struct (leaves, point)

                    let motion =
                        { motion with
                            Point = contactPoint
                            BallCenter = centre world.State.Ball }

                    // A strike that plays the rebound of a stopped or blocked shot ends that shot: it was saved or
                    // blocked, and the new strike starts its own story.
                    match world.State.Ball.Trajectory with
                    | Some(TrajectoryIntent.Struck(shooter, speed, origin, xG)) ->
                        let ball = world.State.Ball

                        let shot result =
                            buffer.Events.Add
                                { Tick = tick
                                  Data = EventData.Shot(shooter, result, xG, speed, origin.X, origin.Y) }

                        match ball.ShotStoppedBy with
                        | Some keeper ->
                            shot (ShotResult.OnTarget true)

                            buffer.Events.Add
                                { Tick = tick
                                  Data = EventData.Save(keeper, shooter) }
                        | None when
                            MatchWorld.lastTouchSide ctx.Ctx world
                            |> ValueOption.exists (fun side ->
                                ValueSome side <> MatchWorld.sideOfPlayer ctx.Ctx shooter)
                            ->
                            shot ShotResult.Blocked
                        | None -> ()
                    | _ -> ()

                    BallPhysics.applyImpulse world impulse pending.Trajectory arrivalGate

                    publish
                        world
                        pending.MotionTaskId
                        MotionEvidencePhase.Confirmed
                        motion
                        pending.Hands
                        TouchSurface.Unspecified
                        predicted
                        (ValueSome incoming)
                        (ValueSome(ballVelocity world.State.Ball))

                    MatchWorld.updateBall world (fun ball ->
                        { ball with
                            PendingStrike = None
                            FootMotion = Some motion })

                    emit tick buffer motion
                    world.Observation.Associate(buffer.Events[buffer.Events.Count - 1], ActionCause impulse.ActionId)

                    if impulse.StrikeKind = StrikeKind.Cross then
                        let attempt =
                            { Tick = tick
                              Data = EventData.CrossAttempt(motion.Actor, origin.X, origin.Y) }

                        buffer.Events.Add attempt
                        world.Observation.Associate(attempt, ActionCause impulse.ActionId)
                    // A receiver can move onside during preparation; the legal snapshot belongs to contact.
                    match pending.Trajectory, impulse.ExecutionContext with
                    | TrajectoryIntent.Aimed(_, receiver, _), ExecutionContext.OpenPlay ->
                        match MatchWorld.slotOf ctx.Ctx pending.Side receiver with
                        | ValueSome receiverSlot ->
                            let frame = (MatchWorld.team world pending.Side).Frame
                            let receiverX = MatchWorld.posX frame receiverSlot
                            let line = MatchWorld.offsideLine world pending.Side
                            let direction = MatchMath.goalDirection pending.Side

                            if
                                float receiverX * direction > max (float line * direction) (float origin.X * direction)
                            then
                                RefereeVAR.markOffsideSnapshot world pending.Side receiverSlot receiverX line tick

                                buffer.Events.Add
                                    { Tick = tick
                                      Data = EventData.Offside receiver }
                        | ValueNone -> ()
                    | _ -> ()

                    match impulse.RestartId, impulse.StrikeKind with
                    | Some id, StrikeKind.Restart kind ->
                        buffer.Events.Add
                            { Tick = tick
                              Data = EventData.RestartContact(id, motion.Actor, kind) }
                    | _ -> ()
            | _ -> ()

            rng
