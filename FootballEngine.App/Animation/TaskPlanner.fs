namespace FootballEngine.Client.Animation

open System
open System.Numerics
open FootballEngine.Core.Match

module TaskPlanner =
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
