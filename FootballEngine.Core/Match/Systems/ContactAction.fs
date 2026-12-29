namespace FootballEngine.Core.Match

open FootballEngine

open System.Numerics

module ContactActionPlanner =
    let private preparationDuration (config: ContactActionConfig) kind =
        match kind with
        | ContactActionKind.ContactContain -> config.ContainPreparation
        | ContactActionKind.ContactShield -> config.ShieldPreparation
        | ContactActionKind.ContactShoulderChallenge -> config.ShoulderPreparation
        | ContactActionKind.ContactStandingTackle -> config.StandingTacklePreparation
        | ContactActionKind.ContactSlidingTackle -> config.SlidingTacklePreparation
        | ContactActionKind.ContactTrap -> config.TrapPreparation
        | ContactActionKind.ContactStrike -> config.StrikePreparation
        | ContactActionKind.ContactHeader -> config.HeaderPreparation

    /// Longest an action can stay committed: a receiver may hold his stance while the ball is still coming to him
    /// (ContactDynamics ends it earlier when it is not); everything else is one move.
    let committedDuration (config: ContactActionConfig) kind =
        match kind with
        | ContactActionKind.ContactTrap -> config.TrapHoldLimit
        | _ -> config.CommittedDuration

    let private motionEffector foot kind =
        match kind, foot with
        | ContactActionKind.ContactHeader, _ -> MotionEffector.Head
        | ContactActionKind.ContactContain, _
        | ContactActionKind.ContactShield, _
        | ContactActionKind.ContactShoulderChallenge, _ -> MotionEffector.Body
        | _, ValueSome ContactFoot.Left -> MotionEffector.LeftFoot
        | _, ValueSome ContactFoot.Right -> MotionEffector.RightFoot
        | _ -> MotionEffector.Body

    // A strike or header contested in a duel keeps the family of the same touch in open play, so the viewer draws
    // them alike. A trap is only the stance: its point is the ball one subtick on, often a metre or more away.
    let private motionFamily kind =
        match kind with
        | ContactActionKind.ContactContain -> MotionFamily.Contain
        | ContactActionKind.ContactShield -> MotionFamily.Shield
        | ContactActionKind.ContactShoulderChallenge -> MotionFamily.Challenge
        | ContactActionKind.ContactStandingTackle -> MotionFamily.Tackle
        | ContactActionKind.ContactSlidingTackle -> MotionFamily.SlidingTackle
        | ContactActionKind.ContactTrap -> MotionFamily.Trap
        | ContactActionKind.ContactStrike -> MotionFamily.FootStrike
        | ContactActionKind.ContactHeader -> MotionFamily.Header

    let private motionPoint (action: ContactAction) =
        Vector3(float32 action.PredictedX, float32 action.PredictedY, float32 action.PredictedZ)

    /// Where a body contact meets the other player: the challenged player, or for a shield the nearest opponent he
    /// holds off. The viewer turns the body toward it. Foot and head contacts meet the ball. This only reads the
    /// world, so the evidence never changes what Core decides.
    let private meetingPoint (ctx: SystemContext) (world: World) side slot (action: ContactAction) =
        match motionEffector action.Foot action.Kind with
        | MotionEffector.Body ->
            let own = (MatchWorld.team world side).Frame
            let rivalSide = MatchWorld.oppOf side
            let rivals = (MatchWorld.team world rivalSide).Frame

            let chosen =
                match action.Target with
                | ValueSome target -> MatchWorld.slotOf ctx.Ctx rivalSide target
                | ValueNone ->
                    let mutable best = ValueNone
                    let mutable bestDistance = System.Single.MaxValue

                    for other = 0 to rivals.PosX.Length - 1 do
                        if MatchWorld.isActiveSlot rivals.Occupancy[other] then
                            let dx = rivals.PosX[other] - own.PosX[slot]
                            let dy = rivals.PosY[other] - own.PosY[slot]
                            let distance = dx * dx + dy * dy

                            if distance < bestDistance then
                                best <- ValueSome other
                                bestDistance <- distance

                    best

            match chosen with
            | ValueSome other when MatchWorld.isActiveSlot rivals.Occupancy[other] ->
                Vector3(rivals.PosX[other], rivals.PosY[other], 0.0f)
            | _ -> motionPoint action
        | _ -> motionPoint action

    let publish (world: World) (action: ContactAction) phase confirmedPoint =
        let ball = world.State.Ball
        let taskId = ActionId.value action.Id

        world.Motion.Append
            { Sequence = 0UL
              TaskId = taskId
              Actor = action.Actor
              Generation = action.Generation
              Family = motionFamily action.Kind
              Effector = motionEffector action.Foot action.Kind
              Surface =
                if action.Kind = ContactActionKind.ContactTrap then
                    TouchSurface.Inside
                else
                    TouchSurface.Unspecified
              Phase = phase
              OccurredAt = world.State.Tick
              AvailableAt = world.State.Tick + 1<subtick>
              StartedAt = action.StartedAt
              CommitAt = action.CommitAt
              EndsAt = action.EndsAt
              PredictedPoint = motionPoint action
              ConfirmedPoint = confirmedPoint
              BallCenter =
                Vector3(float32 ball.Position.X, float32 ball.Position.Y, float32 (ball.Position.Z + ball.Radius))
              IncomingVelocity = ValueNone
              OutgoingVelocity = ValueNone }
        |> ignore

    let prepare
        (ctx: SystemContext)
        (world: World)
        (side: ClubSide)
        (slot: int)
        (kind: ContactActionKind)
        (target: PlayerId voption)
        : ContactAction voption =
        let team = MatchWorld.team world side
        let frame = team.Frame

        let busy =
            match frame.ContactActions[slot] with
            | ValueSome action ->
                action.Generation = frame.ContactGeneration[slot]
                && action.EndsAt > world.State.Tick
                && action.Phase <> ContactActionPhase.ContactActionCancelled
            | ValueNone -> false

        if
            world.State.Flow <> MatchFlow.Live
            || not (MatchWorld.isActiveSlot frame.Occupancy[slot])
            || busy
        then
            ValueNone
        else
            let tick = world.State.Tick
            let profile = MatchWorld.profileOf ctx.Ctx side slot
            let config = ctx.Ctx.Config.ContactAction
            let commitAt = tick + preparationDuration config kind

            let recovery =
                if kind = ContactActionKind.ContactSlidingTackle then
                    config.SlideGroundDuration
                else
                    config.RecoveryDuration

            let endsAt = commitAt + committedDuration config kind + recovery
            let seconds = float (commitAt - tick) / float ctx.Clock.SubTicksPerSecond
            let ball = world.State.Ball
            let predictedX = float ball.Position.X + float ball.Position.Vx * seconds
            let predictedY = float ball.Position.Y + float ball.Position.Vy * seconds

            let predictedZ =
                max
                    0.0
                    (float ball.Position.Z + float ball.Position.Vz * seconds
                     - 0.5 * float ctx.Ctx.Config.Ball.Gravity * seconds * seconds)

            let id = ActionId(0x8000000000000000UL ||| world.Motion.NextSequence)

            let action =
                { Id = id
                  Actor = profile.Id
                  Generation = frame.ContactGeneration[slot]
                  Kind = kind
                  Target = target
                  Phase = ContactActionPhase.ContactActionPreparing
                  StartedAt = tick
                  CommitAt = commitAt
                  EndsAt = endsAt
                  Foot =
                    if kind = ContactActionKind.ContactHeader then
                        ValueNone
                    else
                        ValueSome profile.Morphology.PreferredFoot
                  PredictedX = predictedX * 1.0<meter>
                  PredictedY = predictedY * 1.0<meter>
                  PredictedZ = predictedZ * 1.0<meter>
                  ErrorX = 0.0f
                  ErrorY = 0.0f
                  ErrorZ = 0.0f
                  Sanctioned = false }

            frame.ContactActions[slot] <- ValueSome action

            world.Motion.Append
                { Sequence = 0UL
                  TaskId = ActionId.value id
                  Actor = profile.Id
                  Generation = action.Generation
                  Family = motionFamily action.Kind
                  Effector = motionEffector action.Foot action.Kind
                  Surface =
                    if action.Kind = ContactActionKind.ContactTrap then
                        TouchSurface.Inside
                    else
                        TouchSurface.Unspecified
                  Phase = MotionEvidencePhase.Prepared
                  OccurredAt = tick
                  AvailableAt = tick + 1<subtick>
                  StartedAt = tick
                  CommitAt = commitAt
                  EndsAt = endsAt
                  PredictedPoint = meetingPoint ctx world side slot action
                  ConfirmedPoint = ValueNone
                  BallCenter =
                    Vector3(float32 ball.Position.X, float32 ball.Position.Y, float32 (ball.Position.Z + ball.Radius))
                  IncomingVelocity = ValueNone
                  OutgoingVelocity = ValueNone }
            |> ignore

            ValueSome action
