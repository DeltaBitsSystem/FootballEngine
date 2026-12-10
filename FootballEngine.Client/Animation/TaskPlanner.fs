namespace FootballEngine.Client.Animation

open System
open System.Numerics
open FootballEngine.Core.Match

module TaskPlanner =
    let private locomotion config time (foot: FootPlan) =
        if foot.Phase = SupportPhase.Support || foot.Phase = SupportPhase.ToeOff then
            struct (foot.Anchor, Vector3.Zero)
        else
            Trajectory.evaluate config.TickSeconds time foot.Segment

    let overlayPoint config time (overlay: FootOverlay) =
        if time < overlay.Preparation.Finish then
            Trajectory.evaluatePreparation config.TickSeconds time overlay.Preparation
        else
            Trajectory.evaluate config.TickSeconds time overlay.Recovery

    let socketState tickSeconds time (overlay: FootOverlay) =
        let struct (segment, start, initialVelocity, target) =
            if time < overlay.Preparation.Finish then
                struct (overlay.Preparation, overlay.PreparationSocketStart, overlay.PreparationSocketVelocity, 1.0f)
            else
                struct (overlay.Recovery, overlay.RecoverySocketStart, overlay.RecoverySocketVelocity, 0.0f)

        let duration = (segment.Finish - segment.Start) * tickSeconds

        let u =
            Math.Clamp((time - segment.Start) / (segment.Finish - segment.Start), 0.0f, 1.0f)

        let u2 = u * u
        let u3 = u2 * u

        let value =
            start * (2.0f * u3 - 3.0f * u2 + 1.0f)
            + initialVelocity * duration * (u3 - 2.0f * u2 + u)
            + target * (-2.0f * u3 + 3.0f * u2)

        let velocity =
            (start * (6.0f * u2 - 6.0f * u)
             + initialVelocity * duration * (3.0f * u2 - 4.0f * u + 1.0f)
             + target * (-6.0f * u2 + 6.0f * u))
            / duration

        struct (value, velocity)

    let private landing config time finish (root: MotionRootSample) effector =
        let horizon = max 0.0f (finish - time) * config.TickSeconds

        let future =
            { root with
                Position = root.Position + root.Velocity * horizon }

        SupportPlanner.nominal config future (effector = MotionEffector.LeftFoot)

    let private refreshRecovery config time root effector (overlay: FootOverlay) =
        let finish = overlay.Recovery.Finish
        let target = landing config time finish root effector
        // Before contact the landing does not shape the pose yet, and the recovery leaves the contact point with
        // its own velocity whatever its target, so it is aimed once, when it begins. Retargeting through a long
        // announced swing would only churn the retained overlays.
        if time < overlay.Recovery.Start then
            overlay
        elif
            time < finish - 1.0f
            && Vector3.Distance(target, overlay.Recovery.Target) > config.RetargetDistance
        then
            let struct (mix, velocity) = socketState config.TickSeconds time overlay

            { overlay with
                Recovery = Trajectory.retarget config.TickSeconds time target finish overlay.Recovery
                RecoverySocketStart = mix
                RecoverySocketVelocity = velocity }
        else
            overlay

    let sealFoot
        config
        tick
        (root: MotionRootSample)
        (reservations: TaskReservation[])
        offset
        capacity
        effector
        (foot: FootPlan)
        (previous: FootOverlay)
        =
        let time = float32 tick
        let mutable selected = -1

        for i = offset to offset + capacity - 1 do
            let r = reservations[i]
            let e = r.Evidence

            let family =
                e.Family = MotionFamily.FootStrike
                || e.Family = MotionFamily.Reception
                || e.Family = MotionFamily.Dribble
                || e.Family = MotionFamily.Tackle
                || e.Family = MotionFamily.SlidingTackle

            let pointAvailable =
                e.Phase = MotionEvidencePhase.Prepared || e.ConfirmedPoint.IsSome

            // A confirmation revises the task it confirms: the swing already under way continues through contact. A
            // reception marker is not retained past its tick: kept, it outranked the pass that followed the touch
            // until the carry interval ran out, and that foot then jumped onto the late strike.
            let marker =
                previous.Family = MotionFamily.Reception
                && previous.Recovery.Finish <= previous.Preparation.Start

            let existing = previous.Active && previous.TaskId = e.TaskId && not marker
            // A task announced ahead (the next carry touch) waits for its own start: before toe-off the foot is
            // still the support the gait needs.
            if
                r.Active
                && family
                && e.Effector = effector
                && int e.AvailableAt <= tick
                && int e.StartedAt <= tick
                && int e.EndsAt >= tick
                && pointAvailable
                // Core publishes a reception at the touch, available on its contact tick: that tick is its only one.
                && (int e.CommitAt > tick
                    || existing
                    || (e.Family = MotionFamily.Reception && int e.CommitAt = tick))
            then
                if
                    selected < 0
                    || e.CommitAt < reservations[selected].Evidence.CommitAt
                    || (e.CommitAt = reservations[selected].Evidence.CommitAt
                        && e.TaskId < reservations[selected].Evidence.TaskId)
                then
                    selected <- i

        let struct (current, velocity) =
            if previous.Active && time <= previous.Recovery.Finish then
                overlayPoint config time previous
            else
                locomotion config time foot

        let struct (currentSocket, socketVelocity) =
            if previous.Active && time <= previous.Recovery.Finish then
                socketState config.TickSeconds time previous
            else
                struct (0.0f, 0.0f)

        if selected >= 0 then
            let evidence = reservations[selected].Evidence

            if previous.Active && previous.TaskId = evidence.TaskId then
                { refreshRecovery config time root effector previous with
                    Sequence = evidence.Sequence }
            elif
                evidence.Family = MotionFamily.Reception
                && float32 (int evidence.CommitAt) <= time
            then
                // A reception first seen on its contact tick has nothing left to prepare: it only marks the touch for
                // the matcher, which plays an authored reception onto it, and the foot keeps its path. Reaching for
                // the contact point after the touch dragged the foot back to where the ball had been, and the corpus
                // counted 21 pops instead of 3.
                let stay =
                    { Start = time
                      Finish = time
                      From = current
                      Target = current
                      FromVelocity = velocity
                      TargetVelocity = velocity
                      Clearance = 0.0f }

                { TaskId = evidence.TaskId
                  Sequence = evidence.Sequence
                  Active = true
                  PreparationSocketStart = currentSocket
                  RecoverySocketStart = currentSocket
                  PreparationSocketVelocity = socketVelocity
                  RecoverySocketVelocity = socketVelocity
                  Power = 0.0f
                  Preparation = stay
                  Recovery = stay
                  Family = evidence.Family }
            else
                let target =
                    if evidence.Phase = MotionEvidencePhase.Confirmed then
                        evidence.ConfirmedPoint.Value
                    else
                        evidence.PredictedPoint
                    |> MotionInput.vector

                let commit = float32 (int evidence.CommitAt)
                let finish = max (commit + 1.0f) (float32 (int evidence.EndsAt))
                let landing = landing config time finish root effector

                let preparation =
                    { Start = time
                      Finish = commit
                      From = current
                      Target = target
                      FromVelocity = velocity
                      TargetVelocity = Vector3.Zero
                      Clearance = config.Clearance }

                let recovery =
                    { Start = commit
                      Finish = finish
                      From = target
                      Target = landing
                      FromVelocity = Vector3.Zero
                      TargetVelocity = Vector3.Zero
                      Clearance = 0.0f }

                { TaskId = evidence.TaskId
                  Sequence = evidence.Sequence
                  Active = true
                  PreparationSocketStart = currentSocket
                  RecoverySocketStart = 1.0f
                  PreparationSocketVelocity = socketVelocity
                  RecoverySocketVelocity = 0.0f
                  Power =
                    match evidence.OutgoingVelocity with
                    | ValueSome velocity -> velocity.Length()
                    | ValueNone -> 0.0f
                  Preparation = preparation
                  Recovery = recovery
                  Family = evidence.Family }
        elif previous.Active && time < previous.Recovery.Finish then
            if previous.Sequence = 0UL then
                refreshRecovery config time root effector previous
            else
                let finish = time + max 1.0f (config.SwingSeconds / config.TickSeconds)
                let landing = landing config time finish root effector

                let recovery =
                    { Start = time
                      Finish = finish
                      From = current
                      Target = landing
                      FromVelocity = velocity
                      TargetVelocity = Vector3.Zero
                      Clearance = 0.0f }

                { previous with
                    Sequence = 0UL
                    PreparationSocketStart = currentSocket
                    RecoverySocketStart = currentSocket
                    PreparationSocketVelocity = socketVelocity
                    RecoverySocketVelocity = socketVelocity
                    Preparation =
                        { recovery with
                            Start = time - 1.0f
                            Finish = time }
                    Recovery = recovery }
        else
            FootOverlay.empty

    /// A throw-in or goalkeeper hand action owns both hands and no foot, so its overlay is sealed from the reservations
    /// without touching the support plans. Only the newest live task counts: an older action still in its blend yields to a new one.
    let sealHands config tick (reservations: TaskReservation[]) offset capacity =
        let time = float32 tick
        let fade = config.HandBlendSeconds / config.TickSeconds
        let mutable selected = -1

        for i = offset to offset + capacity - 1 do
            let r = reservations[i]
            let e = r.Evidence
            let finish = max (float32 (int e.CommitAt) + 1.0f) (float32 (int e.EndsAt))

            if
                r.Active
                && (e.Family = MotionFamily.ThrowIn || e.Family = MotionFamily.Goalkeeper)
                && e.Effector = MotionEffector.BothHands
                && time <= finish + fade
                && (selected < 0 || e.TaskId > reservations[selected].Evidence.TaskId)
            then
                selected <- i

        if selected < 0 then
            HandOverlay.empty
        else
            let e = reservations[selected].Evidence

            let point =
                if e.Phase = MotionEvidencePhase.Confirmed && e.ConfirmedPoint.IsSome then
                    e.ConfirmedPoint.Value
                else
                    e.PredictedPoint

            let commit = float32 (int e.CommitAt)
            let rawFinish = max (commit + 1.0f) (float32 (int e.EndsAt))
            let diveGetUp = config.DiveGetUpSeconds / config.TickSeconds

            // A diving keeper's glove reach ends before his get-up starts, so the hands never snap back to the ball
            // once the dive body overlay finishes.
            let finish =
                if e.Family = MotionFamily.Goalkeeper && rawFinish - commit >= diveGetUp then
                    max commit (rawFinish - diveGetUp)
                else
                    rawFinish

            { TaskId = e.TaskId
              Active = true
              IsKeeper = e.Family = MotionFamily.Goalkeeper
              Start = float32 (int e.StartedAt)
              Commit = commit
              Finish = finish
              Ball = MotionInput.vector point }

    /// A fall or stagger is a contact, not a wind-up, so it is sealed from its own record without a preparation.
    /// Its direction comes from the impulse. A body contact or a tackle takes its direction from the point Core
    /// published: the other player for a body contact, the ball for a tackle. Direction and landing side are kept
    /// from the previous boundary so a turning root cannot flip the body between two landings.
    let sealBody
        config
        tick
        (root: MotionRootSample)
        (reservations: TaskReservation[])
        offset
        capacity
        (previous: BodyOverlay)
        =
        let time = float32 tick
        let mutable selected = -1
        let mutable selectedRank = 0

        // Being knocked over, pushed or diving outranks the contact a player was making.
        // Once a dive is sealed, keep it through its recovery even as the keeper's root moves onto the glove point.
        // Only a dive (with enough post-contact ground time to get up) lays the keeper out; a short keeper throw stays upright.
        let isDive (e: MotionEvidence) =
            if e.Family = MotionFamily.Goalkeeper && e.Effector = MotionEffector.BothHands then
                if previous.Active && previous.TaskId = e.TaskId then
                    previous.Kind = BodyKind.Dive
                else
                    let dx = e.PredictedPoint.X - root.Position.X
                    let dy = e.PredictedPoint.Y - root.Position.Y
                    let span = float32 (int e.EndsAt - int e.CommitAt)

                    dx * dx + dy * dy >= config.DiveMinReachMeters * config.DiveMinReachMeters
                    && span >= config.DiveGetUpSeconds / config.TickSeconds
            else
                false

        let rank (e: MotionEvidence) =
            match e.Family with
            | MotionFamily.Fall
            | MotionFamily.Reaction when e.Effector = MotionEffector.Body -> 2
            | MotionFamily.Goalkeeper when isDive e -> 2
            | MotionFamily.Challenge
            | MotionFamily.Shield
            | MotionFamily.Contain
            | MotionFamily.Landing when e.Effector = MotionEffector.Body -> 1
            | MotionFamily.Header when e.Effector = MotionEffector.Head -> 1
            | MotionFamily.Tackle
            | MotionFamily.SlidingTackle -> 1
            | _ -> 0

        let landingSpan = config.LandingDurationSeconds / config.TickSeconds

        for i = offset to offset + capacity - 1 do
            let r = reservations[i]
            let e = r.Evidence
            let order = rank e

            let finish =
                if e.Family = MotionFamily.Landing then
                    max (float32 (int e.EndsAt)) (float32 (int e.StartedAt) + landingSpan)
                else
                    float32 (int e.EndsAt)

            if
                r.Active
                && order > 0
                && time <= finish
                && (selected < 0
                    || order > selectedRank
                    || (order = selectedRank && e.TaskId > reservations[selected].Evidence.TaskId))
            then
                selected <- i
                selectedRank <- order

        if selected < 0 then
            BodyOverlay.empty
        else
            let e = reservations[selected].Evidence
            let yaw = MotionInput.facing root.Facing
            let facing = Vector2(MathF.Sin yaw, MathF.Cos yaw)

            let kind =
                match e.Family with
                | MotionFamily.Fall -> BodyKind.Fall
                | MotionFamily.Reaction -> BodyKind.Stagger
                | MotionFamily.Tackle -> BodyKind.Lunge
                | MotionFamily.SlidingTackle -> BodyKind.Slide
                | MotionFamily.Goalkeeper -> BodyKind.Dive
                | MotionFamily.Header -> BodyKind.Header
                | MotionFamily.Landing -> BodyKind.Landing
                | _ -> BodyKind.Brace

            // Core points are on its pitch plane; the viewer's horizontal plane flips its second axis, as for the push.
            let toward (point: Vector3) =
                let d = Vector2(point.X - root.Position.X, -(point.Y - root.Position.Y))

                if d.LengthSquared() > 1e-6f then
                    Vector2.Normalize d
                else
                    facing

            let direction, prone =
                if previous.Active && previous.TaskId = e.TaskId then
                    previous.Direction, previous.Prone
                else
                    match kind with
                    | BodyKind.Fall
                    | BodyKind.Stagger ->
                        let push =
                            match e.IncomingVelocity with
                            | ValueSome v when v.X * v.X + v.Y * v.Y > 1e-8f -> Vector2(v.X, -v.Y)
                            | _ -> facing

                        let heading = Vector2.Normalize push
                        heading, Vector2.Dot(heading, facing) >= config.FallProneThreshold
                    | BodyKind.Dive -> toward e.PredictedPoint, true
                    | _ -> toward e.PredictedPoint, false

            let finish =
                if kind = BodyKind.Landing then
                    max (float32 (int e.EndsAt)) (float32 (int e.StartedAt) + landingSpan)
                else
                    float32 (int e.EndsAt)

            { TaskId = e.TaskId
              Active = true
              Kind = kind
              Start = float32 (int e.StartedAt)
              Ground = float32 (int e.CommitAt)
              Finish = finish
              Direction = direction
              Prone = prone
              RightLeads = e.Effector = MotionEffector.RightFoot }

    let ingest (reservations: TaskReservation[]) offset capacity (record: MotionEvidence) =
        let mutable slot = -1
        let mutable free = -1

        for index = offset to offset + capacity - 1 do
            let current = reservations[index]

            if current.Active && current.Evidence.TaskId = record.TaskId then
                slot <- index

            if not current.Active || current.Evidence.EndsAt < record.AvailableAt then
                if free < 0 then
                    free <- index

        if slot < 0 then
            slot <- free

        if slot < 0 then
            ValueSome(SupportConflict(record.Actor, record.Effector))
        else
            let previous = reservations[slot]

            let prepared =
                if record.Phase = MotionEvidencePhase.Prepared then
                    int record.AvailableAt
                elif previous.Active && previous.Evidence.TaskId = record.TaskId then
                    previous.PreparedAt
                else
                    -1

            reservations[slot] <-
                { Evidence = record
                  PreparedAt = prepared
                  CancelledAt =
                    if record.Phase = MotionEvidencePhase.Cancelled then
                        int record.AvailableAt
                    else
                        -1
                  Active = record.Phase <> MotionEvidencePhase.Cancelled }

            if
                record.Phase = MotionEvidencePhase.Confirmed
                && record.Effector <> MotionEffector.Body
                && (prepared < 0 || record.AvailableAt >= record.CommitAt)
            then
                ValueSome(InsufficientPreparation(record.Actor, record.TaskId))
            else
                ValueNone
