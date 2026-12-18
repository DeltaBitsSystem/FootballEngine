namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Numerics
open System.Threading
open FootballEngine.Core.Match

[<Struct>]
type private RetainedPlan =
    { Root: MotionRootSample
      Left: FootPlan
      Right: FootPlan
      Acceleration: Vector3
      Lean: Vector3
      Gaze: Vector2
      LeftOverlay: int16
      RightOverlay: int16 }

type MotionCheckpointIdentity =
    { PlannerVersion: int
      ConfigHash: string
      RigHash: string
      ProfileHash: string
      TrackId: uint64 }

type MotionCheckpoint =
    { Identity: MotionCheckpointIdentity
      Tick: int
      Cursor: uint64
      ActorCount: int
      Plans: ActorPlan[]
      Tasks: TaskReservation[] }

module MotionCheckpoint =
    let valid config identity (checkpoint: MotionCheckpoint) =
        checkpoint.Identity = identity
        && checkpoint.Tick >= 0
        && checkpoint.Cursor >= 1UL
        && checkpoint.ActorCount >= 0
        && checkpoint.ActorCount <= config.MaxActors
        && checkpoint.Plans.Length = checkpoint.ActorCount
        && checkpoint.Tasks.Length = checkpoint.ActorCount * config.TasksPerActor
        && (checkpoint.Plans
            |> Array.forall (fun plan -> MotionValidation.plan plan && plan.Tick = checkpoint.Tick))
        && (checkpoint.Plans |> Array.map _.Root.Actor |> Array.distinct |> Array.length) = checkpoint.ActorCount
        && (checkpoint.Tasks
            |> Array.mapi (fun index task ->
                if not task.Active then
                    true
                else
                    let root = checkpoint.Plans[index / config.TasksPerActor].Root

                    MotionContract.evidence task.Evidence
                    && task.Evidence.Actor = root.Actor
                    && task.Evidence.Generation = root.Generation
                    && task.Evidence.Sequence < checkpoint.Cursor
                    && int task.Evidence.AvailableAt <= checkpoint.Tick
                    && task.PreparedAt >= -1
                    && task.PreparedAt <= checkpoint.Tick
                    && task.CancelledAt = -1
                    && task.Evidence.Phase <> MotionEvidencePhase.Cancelled)
            |> Array.forall id)

/// Sequential ownership ends at sealed plans; evaluating a retained plan never advances gait.
type MotionRuntime
    (
        config: AnimationConfig,
        identity: MotionCheckpointIdentity,
        ?historical: bool,
        ?startTick: int,
        ?startCursor: uint64
    ) =
    let accepted: Result<unit, MotionRuntimeError> = Ok()

    let windowTicks =
        if defaultArg historical false then
            config.RecoveryWindowTicks
        else
            config.WindowTicks

    let plans = Array.zeroCreate<RetainedPlan> (windowTicks * config.MaxActors)
    // Parallel to plans: one 2-byte cell per slot holds both the hand and the body pool index (a byte each), so the
    // body overlay costs the retained window nothing; a field inside the record would.
    let overlayIndices = Array.zeroCreate<uint16> (windowTicks * config.MaxActors)
    // A byte per index, 0 meaning none: the pools never hold more distinct overlays than this.
    let maxPooled = 255

    let packIndices hands body =
        uint16 ((body + 1) <<< 8 ||| (hands + 1))

    let handsOf (cell: uint16) = int (cell &&& 0xFFus) - 1
    let bodyOf (cell: uint16) = int (cell >>> 8) - 1
    let ticks = Array.create windowTicks -1
    let counts = Array.zeroCreate<int> windowTicks
    let mutable lastActorIndex = 0
    let current = Array.zeroCreate<ActorPlan> config.MaxActors
    let previousPlans = Array.zeroCreate<ActorPlan> config.MaxActors
    let mutable recovery: MotionRuntime option = None

    let tasks =
        Array.zeroCreate<TaskReservation> (config.MaxActors * config.TasksPerActor)

    let previousTasks = Array.zeroCreate<TaskReservation> tasks.Length
    let currentLeft = Array.create config.MaxActors -1
    let currentRight = Array.create config.MaxActors -1
    let previousLeft = Array.create config.MaxActors -1
    let previousRight = Array.create config.MaxActors -1
    // Sized so a full live window ingests without growing the pool while the fall overlay still fits the two MiB
    // budget; a pool that does run out grows rather than drop a foot task.
    let initialOverlays = if defaultArg historical false then 28 else 120
    let mutable overlays = Array.create initialOverlays FootOverlay.empty
    let mutable overlayReferences = Array.zeroCreate<int> initialOverlays
    // Hands are rare and a live throw repeats the same overlay on every boundary, so they are pooled by content
    // rather than carried in each retained plan.
    let initialHands = if defaultArg historical false then 2 else 4
    let mutable handOverlays = Array.create initialHands HandOverlay.empty
    let mutable handReferences = Array.zeroCreate<int> initialHands

    let retainOverlay (overlay: FootOverlay) previous =
        if not overlay.Active then
            -1
        else
            let mutable index = -1

            if previous >= 0 && overlayReferences[previous] > 0 then
                let saved = overlays[previous]

                if
                    saved.TaskId = overlay.TaskId
                    && saved.Sequence = overlay.Sequence
                    && saved.Recovery.Start = overlay.Recovery.Start
                    && saved.Recovery.Target = overlay.Recovery.Target
                then
                    index <- previous

            if index < 0 then
                let mutable scan = 0

                while scan < overlayReferences.Length && index < 0 do
                    if overlayReferences[scan] = 0 then
                        index <- scan

                    scan <- scan + 1

                if index < 0 then
                    index <- overlays.Length
                    let capacity = overlays.Length * 2
                    Array.Resize(&overlays, capacity)
                    Array.Resize(&overlayReferences, capacity)

                overlays[index] <- overlay

            overlayReferences[index] <- overlayReferences[index] + 1
            index

    let releaseOverlay index =
        if index >= 0 then
            overlayReferences[index] <- overlayReferences[index] - 1

    // Field comparison keeps the per-boundary path free of boxed struct equality.
    let sameHands (a: HandOverlay) (b: HandOverlay) =
        a.TaskId = b.TaskId
        && a.Start = b.Start
        && a.Commit = b.Commit
        && a.Finish = b.Finish
        && a.Ball.X = b.Ball.X
        && a.Ball.Y = b.Ball.Y
        && a.Ball.Z = b.Ball.Z

    let retainHands (hands: HandOverlay) =
        if not hands.Active then
            -1
        else
            let mutable index = -1
            let mutable scan = 0

            while scan < handReferences.Length && index < 0 do
                if handReferences[scan] > 0 && sameHands handOverlays[scan] hands then
                    index <- scan

                scan <- scan + 1

            if index < 0 then
                scan <- 0

                while scan < handReferences.Length && index < 0 do
                    if handReferences[scan] = 0 then
                        index <- scan

                    scan <- scan + 1

                if index < 0 && handReferences.Length < maxPooled then
                    index <- handReferences.Length
                    let capacity = min maxPooled (handReferences.Length * 2)
                    Array.Resize(&handOverlays, capacity)
                    Array.Resize(&handReferences, capacity)

                if index >= 0 then
                    handOverlays[index] <- hands

            // A full pool drops the overlay rather than overflow its byte; far more than a window ever holds.
            if index >= 0 then
                handReferences[index] <- handReferences[index] + 1

            index

    let releaseHands index =
        if index >= 0 then
            handReferences[index] <- handReferences[index] - 1

    // A body task is a few contact ticks, so its overlay is pooled by content exactly like a throw's hands.
    let initialBodies = if defaultArg historical false then 2 else 4
    let mutable bodyOverlays = Array.create initialBodies BodyOverlay.empty
    let mutable bodyReferences = Array.zeroCreate<int> initialBodies

    let sameBody (a: BodyOverlay) (b: BodyOverlay) =
        a.TaskId = b.TaskId
        && a.Kind = b.Kind
        && a.Start = b.Start
        && a.Ground = b.Ground
        && a.Finish = b.Finish
        && a.Direction.X = b.Direction.X
        && a.Direction.Y = b.Direction.Y
        && a.Prone = b.Prone

    let retainBody (body: BodyOverlay) =
        if not body.Active then
            -1
        else
            let mutable index = -1
            let mutable scan = 0

            while scan < bodyReferences.Length && index < 0 do
                if bodyReferences[scan] > 0 && sameBody bodyOverlays[scan] body then
                    index <- scan

                scan <- scan + 1

            if index < 0 then
                scan <- 0

                while scan < bodyReferences.Length && index < 0 do
                    if bodyReferences[scan] = 0 then
                        index <- scan

                    scan <- scan + 1

                if index < 0 && bodyReferences.Length < maxPooled then
                    index <- bodyReferences.Length
                    let capacity = min maxPooled (bodyReferences.Length * 2)
                    Array.Resize(&bodyOverlays, capacity)
                    Array.Resize(&bodyReferences, capacity)

                if index >= 0 then
                    bodyOverlays[index] <- body

            // A full pool drops the overlay rather than overflow its byte; far more than a window ever holds.
            if index >= 0 then
                bodyReferences[index] <- bodyReferences[index] + 1

            index

    let releaseBody index =
        if index >= 0 then
            bodyReferences[index] <- bodyReferences[index] - 1

    let expand tick (plan: RetainedPlan) (cell: uint16) : ActorPlan =
        let handIndex = handsOf cell
        let bodyIndex = bodyOf cell
        let (PlayerId identity) = plan.Root.Actor

        let seed =
            uint64 (uint32 identity) * 0x9E3779B97F4A7C15UL + uint64 plan.Root.Generation

        { Root = plan.Root
          Tick = tick
          Left = plan.Left
          Right = plan.Right
          LeftOverlay =
            if plan.LeftOverlay < 0s then
                FootOverlay.empty
            else
                overlays[int plan.LeftOverlay]
          RightOverlay =
            if plan.RightOverlay < 0s then
                FootOverlay.empty
            else
                overlays[int plan.RightOverlay]
          Hands =
            if handIndex < 0 then
                HandOverlay.empty
            else
                handOverlays[handIndex]
          Body =
            if bodyIndex < 0 then
                BodyOverlay.empty
            else
                bodyOverlays[bodyIndex]
          Acceleration = plan.Acceleration
          Lean = plan.Lean
          Gaze = plan.Gaze
          Seed = seed }

    let store slot actor (plan: ActorPlan) left right hands body =
        plans[slot * config.MaxActors + actor] <-
            { Root = plan.Root
              Left = plan.Left
              Right = plan.Right
              LeftOverlay = int16 left
              RightOverlay = int16 right
              Acceleration = plan.Acceleration
              Lean = plan.Lean
              Gaze = plan.Gaze }

        overlayIndices[slot * config.MaxActors + actor] <- packIndices hands body

    let mutable actorCount = 0
    // A runtime opened by a seek starts at the first boundary it will receive, not at kickoff.
    let mutable frontier = defaultArg startTick 0 - 1
    // The frontier of a seek is the tick before the first boundary, which was never ingested, so it is not a duplicate.
    let mutable awaitingStart = startTick.IsSome
    let mutable cursor = defaultArg startCursor 1UL
    let mutable epoch = 0UL
    let mutable closed = false
    let mutable residualCount = 0UL

    let findActor actor =
        let mutable index = 0
        let mutable found = -1

        while index < actorCount && found < 0 do
            if current[index].Root.Actor = actor then
                found <- index

            index <- index + 1

        found

    member _.Frontier = frontier
    member _.Epoch = epoch
    member _.ResidualCount = residualCount
    member _.ActorCount = actorCount
    member _.Config = config
    member _.RetentionTicks = windowTicks
    member _.Identity = identity

    member this.PublishRecovery(work: MotionRuntime, expectedEpoch: uint64) =
        if closed then
            Error RuntimeClosed
        elif expectedEpoch <> epoch then
            Error StaleEpoch
        elif
            work.Identity <> identity
            || work.Config <> config
            || obj.ReferenceEquals(work, this)
        then
            Error IncompatibleCheckpoint
        else
            recovery <- Some work
            Ok()

    member this.Ingest(boundary: MotionBoundary) =
        let tick = int boundary.Tick

        if closed then
            Error RuntimeClosed
        elif not awaitingStart && frontier >= 0 && tick = frontier then
            accepted
        elif tick <> frontier + 1 then
            Error(NonCanonicalBoundary(frontier + 1, tick))
        elif boundary.Roots.Length > config.MaxActors then
            Error(ActorCapacityExceeded(config.MaxActors, boundary.Roots.Length))
        elif boundary.Roots |> Array.exists (fun root -> not (MotionContract.root root)) then
            Error InvalidMotionBoundary
        else
            let mutable invalid = false

            for index = 0 to boundary.Roots.Length - 1 do
                for other = 0 to index - 1 do
                    if boundary.Roots[index].Actor = boundary.Roots[other].Actor then
                        invalid <- true

            let mutable nextCursor = cursor
            let mutable sequenceError = None

            for record in boundary.Evidence do
                if not (MotionContract.evidence record) || record.AvailableAt > boundary.Tick then
                    invalid <- true

                if record.Sequence <> nextCursor && sequenceError.IsNone then
                    sequenceError <- Some(MotionSequenceGap(nextCursor, record.Sequence))

                nextCursor <- record.Sequence + 1UL

            if invalid then Error InvalidMotionBoundary
            elif sequenceError.IsSome then Error sequenceError.Value
            else this.IngestValidated boundary

    member private _.IngestValidated(boundary: MotionBoundary) =
        let tick = int boundary.Tick
        let previousCount = actorCount
        Array.Copy(current, previousPlans, current.Length)
        Array.Copy(tasks, previousTasks, tasks.Length)
        Array.Copy(currentLeft, previousLeft, currentLeft.Length)
        Array.Copy(currentRight, previousRight, currentRight.Length)
        Array.Clear tasks
        actorCount <- boundary.Roots.Length

        for actor = 0 to actorCount - 1 do
            let root = boundary.Roots[actor]
            let mutable previousIndex = -1
            let mutable scan = 0

            while scan < previousCount && previousIndex < 0 do
                if previousPlans[scan].Root.Actor = root.Actor then
                    previousIndex <- scan

                scan <- scan + 1

            let previous =
                if previousIndex < 0 then
                    current[actor]
                else
                    previousPlans[previousIndex]

            current[actor] <-
                if
                    frontier < 0
                    || previousIndex < 0
                    || root.Actor <> previous.Root.Actor
                    || root.Generation <> previous.Root.Generation
                    || root.Active <> previous.Root.Active
                then
                    SupportPlanner.initialize config tick root
                else
                    SupportPlanner.advance config tick root previous

            if
                previousIndex >= 0
                && previous.Root.Generation = root.Generation
                && previous.Root.Active = root.Active
            then
                currentLeft[actor] <- previousLeft[previousIndex]
                currentRight[actor] <- previousRight[previousIndex]
            else
                currentLeft[actor] <- -1
                currentRight[actor] <- -1

            if previousIndex >= 0 && previous.Root.Generation = root.Generation then
                Array.Copy(
                    previousTasks,
                    previousIndex * config.TasksPerActor,
                    tasks,
                    actor * config.TasksPerActor,
                    config.TasksPerActor
                )

        for record in boundary.Evidence do
            let actor = findActor record.Actor

            if actor >= 0 && current[actor].Root.Generation = record.Generation then
                match TaskPlanner.ingest tasks (actor * config.TasksPerActor) config.TasksPerActor record with
                | ValueSome _ -> residualCount <- residualCount + 1UL
                | ValueNone -> ()

            // Retired participation still consumes journal sequence without reserving a new actor's limbs.
            cursor <- record.Sequence + 1UL

        for actor = 0 to actorCount - 1 do
            let plan = current[actor]
            let offset = actor * config.TasksPerActor

            current[actor] <-
                { plan with
                    LeftOverlay =
                        TaskPlanner.sealFoot
                            config
                            tick
                            plan.Root
                            tasks
                            offset
                            config.TasksPerActor
                            MotionEffector.LeftFoot
                            plan.Left
                            plan.LeftOverlay
                    RightOverlay =
                        TaskPlanner.sealFoot
                            config
                            tick
                            plan.Root
                            tasks
                            offset
                            config.TasksPerActor
                            MotionEffector.RightFoot
                            plan.Right
                            plan.RightOverlay
                    Hands = TaskPlanner.sealHands config tick tasks offset config.TasksPerActor
                    Body = TaskPlanner.sealBody config tick plan.Root tasks offset config.TasksPerActor plan.Body }

        let slot = tick % windowTicks

        if ticks[slot] >= 0 then
            for actor = 0 to counts[slot] - 1 do
                let old = plans[slot * config.MaxActors + actor]
                releaseOverlay (int old.LeftOverlay)
                releaseOverlay (int old.RightOverlay)
                let cell = overlayIndices[slot * config.MaxActors + actor]
                releaseHands (handsOf cell)
                releaseBody (bodyOf cell)

        for actor = 0 to actorCount - 1 do
            let plan = current[actor]
            currentLeft[actor] <- retainOverlay plan.LeftOverlay currentLeft[actor]
            currentRight[actor] <- retainOverlay plan.RightOverlay currentRight[actor]
            store slot actor plan currentLeft[actor] currentRight[actor] (retainHands plan.Hands) (retainBody plan.Body)

        ticks[slot] <- tick
        counts[slot] <- actorCount
        frontier <- tick
        awaitingStart <- false
        accepted

    member _.TryPlan(actor: PlayerId, time: MotionTime) =
        let tick = min frontier time.Tick
        let oldest = max 0 (frontier - windowTicks + 1)

        if closed then
            Error RuntimeClosed
        elif tick < oldest || tick < 0 || ticks[tick % windowTicks] <> tick then
            Error(WindowExpired oldest)
        else
            let mutable index = 0
            let mutable found = ValueNone
            let offset = (tick % windowTicks) * config.MaxActors

            while index < counts[tick % windowTicks] && found.IsNone do
                let plan = plans[offset + index]

                if plan.Root.Actor = actor then
                    found <- ValueSome(expand tick plan overlayIndices[offset + index])

                index <- index + 1

            Ok found

    member _.Checkpoint() =
        { Identity = identity
          Tick = frontier
          Cursor = cursor
          ActorCount = actorCount
          Plans = current[0 .. actorCount - 1]
          Tasks = tasks[0 .. actorCount * config.TasksPerActor - 1] }

    member _.BeginSeek() =
        epoch <- epoch + 1UL
        recovery <- None
        epoch

    member _.Restore(checkpoint: MotionCheckpoint, expectedEpoch: uint64) =
        if closed then
            Error RuntimeClosed
        elif expectedEpoch <> epoch then
            Error StaleEpoch
        elif not (MotionCheckpoint.valid config identity checkpoint) then
            Error IncompatibleCheckpoint
        else
            Array.Fill(ticks, -1)
            Array.Clear current
            Array.Clear tasks
            Array.Clear overlayReferences
            Array.Clear handReferences
            Array.Clear bodyReferences
            Array.Fill(currentLeft, -1)
            Array.Fill(currentRight, -1)
            Array.Copy(checkpoint.Plans, current, checkpoint.ActorCount)
            Array.Copy(checkpoint.Tasks, tasks, checkpoint.Tasks.Length)
            actorCount <- checkpoint.ActorCount
            frontier <- checkpoint.Tick
            awaitingStart <- false
            cursor <- checkpoint.Cursor

            if frontier >= 0 then
                let slot = frontier % windowTicks
                ticks[slot] <- frontier
                counts[slot] <- actorCount

                for actor = 0 to actorCount - 1 do
                    let plan = current[actor]
                    currentLeft[actor] <- retainOverlay plan.LeftOverlay -1
                    currentRight[actor] <- retainOverlay plan.RightOverlay -1

                    store
                        slot
                        actor
                        plan
                        currentLeft[actor]
                        currentRight[actor]
                        (retainHands plan.Hands)
                        (retainBody plan.Body)

            Ok()

    member _.Close() =
        epoch <- epoch + 1UL
        closed <- true
        recovery <- None

    interface IMotionPlanSource with
        member _.TryCopyPlan(actor, time, plan) =
            let tick = min frontier time.Tick
            let mutable found = false

            if
                not closed
                && tick >= max 0 (frontier - windowTicks + 1)
                && tick >= 0
                && ticks[tick % windowTicks] = tick
            then
                let slot = tick % windowTicks
                let count = counts[slot]
                let offset = slot * config.MaxActors

                // MotionMatching queries 6-8 consecutive ticks for the same actor; checking the previous index first hits in O(1).
                let hint = Volatile.Read(&lastActorIndex)

                if hint >= 0 && hint < count && plans[offset + hint].Root.Actor = actor then
                    plan <- expand tick plans[offset + hint] overlayIndices[offset + hint]
                    found <- true
                else
                    let mutable index = 0

                    while index < count && not found do
                        if plans[offset + index].Root.Actor = actor then
                            plan <- expand tick plans[offset + index] overlayIndices[offset + index]
                            Volatile.Write(&lastActorIndex, index)
                            found <- true

                        index <- index + 1

            if not found then
                match recovery with
                | Some work when time.Tick <= work.Frontier ->
                    found <- (work :> IMotionPlanSource).TryCopyPlan(actor, time, &plan)
                | _ -> ()

            found
