namespace FootballEngine.Core.Match

open FootballEngine

open System
open System.IO
open Fenix.Engine.Core

type MatchSession =
    { Systems: CompiledSchedule
      Input: MatchInput
      Mode: MatchRunMode
      World: World
      Buffer: EventBuffer
      mutable Rng: Rng
      mutable Pending: MatchCommand list
      mutable Commands: MatchCommand list
      Events: ResizeArray<MatchEvent>
      ReplayWriter: Replay.ReplayWriter option
      AppliedOutput: MatchEvent[]
      MotionScratch: MotionEvidence[]
      ProducedEvents: ResizeArray<MatchEvent>
      ProducedPoses: ResizeArray<Replay.ReplaySnapshot>
      ProducedMotion: ResizeArray<MotionBoundary>
      mutable MotionCursor: uint64
      mutable Finished: MatchOutcome option }

module MatchSession =

    let private captureMotion (session: MatchSession) =
        let ball =
            let position = session.World.State.Ball.Position

            System.Numerics.Vector3(
                float32 position.X,
                float32 position.Y,
                float32 (position.Z + session.World.State.Ball.Radius)
            )

        let gaze = session.Input.EffectiveConfig.Balance.Gaze
        let live = session.World.State.Flow = MatchFlow.Live
        let tick = session.World.State.Tick

        let ballVelocity =
            let velocity = session.World.State.Ball.Position
            System.Numerics.Vector2(float32 velocity.Vx, float32 velocity.Vy)

        let holding =
            match session.World.State.Ball.Control with
            | BallControl.Receiving(side, player, _)
            | BallControl.Controlled(side, player) -> ValueSome struct (side, ValueSome player)
            | BallControl.Contesting _ -> ValueNone
            | BallControl.Free
            | BallControl.Airborne ->
                match session.World.State.Ball.Trajectory with
                | Some(TrajectoryIntent.Aimed(passer, _, _)) ->
                    if Array.contains passer session.World.Home.RosterIds then
                        ValueSome struct (ClubSide.Home, ValueNone)
                    else
                        ValueSome struct (ClubSide.Away, ValueNone)
                | _ -> ValueNone

        let positions (team: TeamWorld) =
            let points = Array.zeroCreate<System.Numerics.Vector2> team.RosterIds.Length
            let mutable n = 0

            for slot = 0 to team.RosterIds.Length - 1 do
                if MatchWorld.isActiveSlot team.Frame.Occupancy[slot] then
                    points[n] <- System.Numerics.Vector2(team.Frame.PosX[slot], team.Frame.PosY[slot])
                    n <- n + 1

            System.ArraySegment(points, 0, n)

        let homePositions = positions session.World.Home
        let awayPositions = positions session.World.Away

        let guard = session.Input.EffectiveConfig.Balance.Guard
        let ballSpot = System.Numerics.Vector2(ball.X, ball.Y)

        // The outfield player of the side without the ball who is nearest to a carrier within reach.
        let defender side (team: TeamWorld) =
            match holding with
            | ValueSome struct (holder, ValueSome _) when live && holder <> side ->
                let mutable nearest = -1
                let mutable gap = float32 guard.DefenderRange

                for slot = 0 to team.RosterIds.Length - 1 do
                    if
                        MatchWorld.isActiveSlot team.Frame.Occupancy[slot]
                        && (MatchWorld.profileOf session.Input.Context side slot).Role
                           <> SlotRole.Goalkeeper
                    then
                        let away =
                            System.Numerics.Vector2.Distance(
                                System.Numerics.Vector2(team.Frame.PosX[slot], team.Frame.PosY[slot]),
                                ballSpot
                            )

                        if away < gap then
                            gap <- away
                            nearest <- slot

                nearest
            | _ -> -1

        let countActive (team: TeamWorld) =
            let occupancy = team.Frame.Occupancy
            let mutable n = 0

            for slot = 0 to team.RosterIds.Length - 1 do
                if MatchWorld.isActiveSlot occupancy[slot] then
                    n <- n + 1

            n

        let fillTeam side (team: TeamWorld) (dst: MotionRootSample[]) (startIndex: int) =
            let frame = team.Frame
            let occupancy = frame.Occupancy
            let posX, posY, posZ = frame.PosX, frame.PosY, frame.PosZ
            let velX, velY, velZ = frame.VelX, frame.VelY, frame.VelZ
            let facing = frame.BodyFacing
            let angVel = frame.BodyAngularVelocity
            let cond = frame.Condition
            let gait = frame.GaitPhase
            let gen = frame.ContactGeneration
            let roster = team.RosterIds

            let opponents =
                if side = ClubSide.Home then
                    awayPositions
                else
                    homePositions

            let mutable idx = startIndex
            let defending = defender side team

            // His own goal is the end his side does not attack; a ball his side has is no threat to it.
            let threatened =
                live
                && (match holding with
                    | ValueSome struct (holder, _) -> holder <> side
                    | ValueNone -> true)
                && abs (float32 (MatchMath.ownGoalX side) - ball.X) < float32 guard.KeeperRange

            for slot = 0 to roster.Length - 1 do
                if MatchWorld.isActiveSlot occupancy[slot] then
                    let profile = MatchWorld.profileOf session.Input.Context side slot

                    let interest =
                        match holding with
                        | ValueSome struct (_, ValueSome player) when player = roster[slot] -> Interest.Carrier
                        | ValueSome struct (holder, _) when holder = side -> Interest.TeamMate
                        | _ -> Interest.Other

                    dst[idx] <-
                        { Actor = roster[slot]
                          Generation = gen[slot]
                          Position = System.Numerics.Vector3(posX[slot], posY[slot], posZ[slot])
                          Velocity = System.Numerics.Vector3(velX[slot], velY[slot], velZ[slot])
                          Facing = facing[slot]
                          AngularVelocity = angVel[slot]
                          Condition = cond[slot]
                          GaitPhase = gait[slot]
                          Guard =
                            if System.Numerics.Vector2(velX[slot], velY[slot]).Length() > float32 guard.TopSpeed then
                                GuardStance.Relaxed
                            elif slot = defending then
                                GuardStance.Defending
                            elif threatened && profile.Role = SlotRole.Goalkeeper then
                                GuardStance.Goalkeeping
                            else
                                GuardStance.Relaxed
                          AttentionTarget =
                            ValueSome(
                                if live then
                                    Attention.player
                                        gaze
                                        roster[slot]
                                        tick
                                        interest
                                        (float profile.Vision / 100.0)
                                        (System.Numerics.Vector2(posX[slot], posY[slot]))
                                        facing[slot]
                                        ball
                                        ballVelocity
                                        (System.ReadOnlySpan<_>.op_Implicit opponents)
                                else
                                    ball
                            )
                          Morphology = profile.Morphology
                          Active = true }

                    idx <- idx + 1

            idx

        let official actor assisting (o: MatchOfficial) =
            { Actor = actor
              Generation = 0
              Position = System.Numerics.Vector3(float32 o.X, float32 o.Y, 0.0f)
              Velocity = System.Numerics.Vector3(float32 o.Vx, float32 o.Vy, 0.0f)
              Facing = float32 o.Facing
              AngularVelocity = float32 o.Turning
              // Officials do not tire in the engine, so they move with a fresh player's gait.
              Condition = 1.0f
              GaitPhase = o.Gait
              Guard = GuardStance.Relaxed
              AttentionTarget =
                ValueSome(
                    if live && assisting then
                        Attention.assistant gaze actor tick (System.Numerics.Vector2(float32 o.X, float32 o.Y)) ball
                    else
                        ball
                )
              Morphology = PhysicalMorphology.standard
              Active = true }

        let officials = session.World.Officials

        match session.World.Motion.Read(session.MotionCursor, session.World.State.Tick, session.MotionScratch) with
        | Error error -> Error(InvalidAdvanceBoundary(sprintf "motion journal recovery required: %A" error))
        | Ok(struct (cursor, count)) ->
            session.MotionCursor <- cursor
            let totalRoots = countActive session.World.Home + countActive session.World.Away + 3
            let roots = Array.zeroCreate<MotionRootSample> totalRoots
            let afterHome = fillTeam ClubSide.Home session.World.Home roots 0
            let afterAway = fillTeam ClubSide.Away session.World.Away roots afterHome
            roots[afterAway] <- official OfficialActor.referee false officials.Referee
            roots[afterAway + 1] <- official OfficialActor.nearAssistant true officials.NearAssistant
            roots[afterAway + 2] <- official OfficialActor.farAssistant true officials.FarAssistant

            Ok
                { Tick = session.World.State.Tick
                  Roots = roots
                  Evidence =
                    if count = 0 then
                        [||]
                    else
                        session.MotionScratch[0 .. count - 1] }

    let initialMotion (session: MatchSession) =
        if session.World.State.Tick <> 0<subtick> then
            Error(InvalidAdvanceBoundary "initial motion is available only at session creation")
        else
            captureMotion session

    /// The boundary a viewer needs to stand everyone where the session is, for a seek that ran out of match and has no
    /// stretch of play to warm up with.
    let currentMotion (session: MatchSession) = captureMotion session

    let motionBlock tick (session: MatchSession) =
        match session.ReplayWriter with
        | Some writer -> writer.ReadMotionBlock tick
        | None -> Error "this session does not retain a motion archive"

    // Event identity hashing changed to a non-allocating structural form.
    let private checkpointVersion = 8
    let maxTicks = 400000<subtick>
    // A journal accepted by the session must fit the same bounded checkpoint reader.
    let maxCommands = 100000

    let private writeCommand (writer: BinaryWriter) (command: MatchCommand) =
        writer.Write(int command.EffectiveTick)
        writer.Write command.Sequence
        writer.Write command.Revision
        writer.Write command.Manager

        match command.Action with
        | ChangeTactics tactics ->
            writer.Write 0
            TacticsConfig.write writer tactics
        | RequestSubstitution(PlayerId outgoing, PlayerId incoming) ->
            writer.Write 1
            writer.Write outgoing
            writer.Write incoming

    let private readCommand (reader: BinaryReader) =
        let tick = reader.ReadInt32() * 1<subtick>
        let sequence = reader.ReadUInt64()
        let revision = reader.ReadUInt64()
        let manager = reader.ReadUInt64()

        let action =
            match reader.ReadInt32() with
            | 0 -> ChangeTactics(TacticsConfig.read reader)
            | 1 -> RequestSubstitution(PlayerId(reader.ReadInt32()), PlayerId(reader.ReadInt32()))
            | _ -> raise (InvalidDataException "checkpoint contains an unknown command action")

        { EffectiveTick = tick
          Sequence = sequence
          Revision = revision
          Manager = manager
          Action = action }

    let private writeCommands (writer: BinaryWriter) (commands: MatchCommand list) =
        writer.Write commands.Length
        commands |> List.iter (writeCommand writer)

    let private readCommands (reader: BinaryReader) : MatchCommand list =
        let count = reader.ReadInt32()

        if count < 0 || count > maxCommands then
            raise (InvalidDataException "checkpoint command count is outside the supported range")

        [ for _ in 1..count -> readCommand reader ]

    let private writeRng (writer: BinaryWriter) (rng: Rng) =
        writer.Write rng.S0
        writer.Write rng.S1
        writer.Write rng.S2
        writer.Write rng.S3

    let private readRng (reader: BinaryReader) =
        { S0 = reader.ReadUInt64()
          S1 = reader.ReadUInt64()
          S2 = reader.ReadUInt64()
          S3 = reader.ReadUInt64() }

    let private writeMode (writer: BinaryWriter) mode =
        match mode with
        | MatchRunMode.Fast -> writer.Write 0
        | MatchRunMode.Live policy ->
            writer.Write 1
            writer.Write(int policy.WorkerSlice)
            writer.Write(int policy.PoseEvery)
            writer.Write(int policy.SemanticEvery)
            writer.Write policy.BufferCapacity
            writer.Write policy.PresentationDelay.Ticks
        | MatchRunMode.Archive interval ->
            writer.Write 2
            writer.Write(int interval)

    let private readMode (reader: BinaryReader) =
        match reader.ReadInt32() with
        | 0 -> Ok MatchRunMode.Fast
        | 1 ->
            let workerSlice = reader.ReadInt32() * 1<tickDelta>
            let poseEvery = reader.ReadInt32() * 1<tickDelta>
            let semanticEvery = reader.ReadInt32() * 1<tickDelta>
            let bufferCapacity = reader.ReadInt32()
            let presentationDelay = TimeSpan.FromTicks(reader.ReadInt64())

            Ok(
                MatchRunMode.Live
                    { WorkerSlice = workerSlice
                      PoseEvery = poseEvery
                      SemanticEvery = semanticEvery
                      BufferCapacity = bufferCapacity
                      PresentationDelay = presentationDelay }
            )
        | 2 ->
            let interval = reader.ReadInt32() * 1<tickDelta>

            if interval <= 0<tickDelta> then
                Error "checkpoint replay interval must be positive"
            else
                Ok(MatchRunMode.Archive interval)
        | _ -> Error "checkpoint contains an unknown run mode"

    let serializeCheckpoint (checkpoint: MatchCheckpoint) : byte[] =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream)
        writer.Write(0x46454348)
        writer.Write checkpoint.Version
        writer.Write checkpoint.MatchId
        writer.Write checkpoint.Seed
        writer.Write checkpoint.EngineVersion
        writer.Write checkpoint.Revision
        writer.Write checkpoint.InputHash
        writeMode writer checkpoint.Mode
        writer.Write(int checkpoint.Frontier)
        writeRng writer checkpoint.Rng
        writeCommands writer checkpoint.Commands
        writeCommands writer checkpoint.Pending
        writer.Write checkpoint.EventsHash
        writer.Write checkpoint.TraceCount
        DefensiveCheckpoint.write writer checkpoint.HomeDefense
        DefensiveCheckpoint.write writer checkpoint.AwayDefense
        AttackCheckpoint.write writer checkpoint.HomeAttack
        AttackCheckpoint.write writer checkpoint.AwayAttack
        writer.Flush()
        stream.ToArray()

    let deserializeCheckpoint (data: byte[]) : Result<MatchCheckpoint, MatchContractError> =
        try
            use stream = new MemoryStream(data)
            use reader = new BinaryReader(stream)

            if reader.ReadInt32() <> 0x46454348 then
                Error(InvalidCheckpoint "checkpoint magic does not match")
            else
                let version = reader.ReadInt32()

                if version <> checkpointVersion then
                    Error(InvalidCheckpoint "checkpoint version is not supported")
                else
                    let matchId = reader.ReadUInt64()
                    let seed = reader.ReadUInt64()
                    let engineVersion = reader.ReadString()
                    let revision = reader.ReadUInt64()
                    let inputHash = reader.ReadUInt64()

                    match readMode reader with
                    | Error message -> Error(InvalidCheckpoint message)
                    | Ok mode ->
                        let checkpoint =
                            { Version = version
                              MatchId = matchId
                              Seed = seed
                              EngineVersion = engineVersion
                              Revision = revision
                              InputHash = inputHash
                              Mode = mode
                              Frontier = reader.ReadInt32() * 1<subtick>
                              Rng = readRng reader
                              Commands = readCommands reader
                              Pending = readCommands reader
                              EventsHash = reader.ReadUInt64()
                              TraceCount = reader.ReadInt32()
                              HomeDefense = DefensiveCheckpoint.read reader
                              AwayDefense = DefensiveCheckpoint.read reader
                              HomeAttack = AttackCheckpoint.read reader
                              AwayAttack = AttackCheckpoint.read reader }

                        if checkpoint.Frontier < 0<subtick> || checkpoint.TraceCount < 0 then
                            Error(InvalidCheckpoint "checkpoint contains a negative frontier or trace count")
                        elif stream.Position <> stream.Length then
                            Error(InvalidCheckpoint "checkpoint contains trailing data")
                        else
                            Ok checkpoint
        with
        | :? EndOfStreamException -> Error(InvalidCheckpoint "checkpoint is truncated")
        | :? InvalidDataException as error -> Error(InvalidCheckpoint error.Message)
        | :? IOException as error -> Error(InvalidCheckpoint error.Message)

    let checkpoint (session: MatchSession) : MatchCheckpoint =
        { Version = checkpointVersion
          MatchId = session.Input.MatchId
          Seed = session.Input.Seed
          EngineVersion = session.Input.EngineVersion
          Revision = session.Input.EffectiveConfig.Revision
          InputHash = MatchJob.inputHash session.Input
          Mode = session.Mode
          Frontier = session.World.State.Tick
          Rng = session.Rng
          Commands = session.Commands
          Pending = session.Pending
          EventsHash = MatchOutcomeHash.eventsHash (List.ofSeq session.Events)
          TraceCount = session.World.Observation.Count
          HomeDefense = DefensiveCheckpoint.snapshot session.World.Home
          AwayDefense = DefensiveCheckpoint.snapshot session.World.Away
          HomeAttack = CollectiveAttackState.snapshot session.World.Home.Attack
          AwayAttack = CollectiveAttackState.snapshot session.World.Away.Attack }

    let observations (session: MatchSession) = session.World.Observation.Snapshot()

    let replayCommands (session: MatchSession) = session.Commands

    let private orderedCommands commands =
        let ordered = commands |> List.sortBy (fun c -> c.EffectiveTick, c.Sequence)

        if ordered <> commands then
            Error(InvalidCommandOrder "MatchCommand must be supplied in effective tick and sequence order")
        elif
            commands
            |> List.pairwise
            |> List.exists (fun (a, b) -> a.EffectiveTick = b.EffectiveTick && a.Sequence >= b.Sequence)
        then
            Error(InvalidCommandOrder "MatchCommand sequence must increase within a tick")
        else
            Ok()

    let private sideForManager (input: MatchInput) manager =
        if manager = input.Context.HomeClub.Id then
            Some ClubSide.Home
        elif manager = input.Context.AwayClub.Id then
            Some ClubSide.Away
        else
            None

    let private lineupFor (ctx: MatchContext) side =
        if side = ClubSide.Home then
            ctx.HomeLineup
        else
            ctx.AwayLineup

    let private slotOfPlayer (ctx: MatchContext) side player =
        lineupFor ctx side
        |> fun l -> l.Profiles |> Array.tryFindIndex (fun p -> p.Id = player)

    /// The same outgoing rule EventApply applies: an injured player off the pitch still waits for his replacement.
    let private canGoOff (team: TeamWorld) slot =
        match team.Frame.Occupancy.[slot] with
        | OccupancyKind.Active _
        | OccupancyKind.Sidelined { Reason = PlayerOutReason.Injury } -> true
        | OccupancyKind.Sidelined _ -> false

    let private isAvailableSubstitute (lineup: Lineup) (team: TeamWorld) slot player =
        slot >= lineup.StarterCount
        && not (Set.contains player team.Substitution.UsedIncoming)
        && match team.Frame.Occupancy.[slot] with
           | OccupancyKind.Sidelined { Reason = PlayerOutReason.Substituted } -> true
           | _ -> false

    let private validateCommand (session: MatchSession) (command: MatchCommand) =
        if session.Finished.IsSome || session.World.State.Flow = MatchFlow.MatchEnded then
            Error SessionAlreadyFinished
        elif command.EffectiveTick >= maxTicks then
            Error(InvalidCommandTiming "MatchCommand cannot take effect at or beyond the session safety limit")
        elif command.Revision <> session.Input.EffectiveConfig.Revision then
            Error(InvalidCommandRevision "MatchCommand revision does not match the session configuration")
        elif command.EffectiveTick < session.World.State.Tick then
            Error(InvalidCommandTiming "MatchCommand is earlier than the published frontier")
        else
            match sideForManager session.Input command.Manager with
            | None -> Error(InvalidCommandManager "manager does not own either team in this match")
            | Some side ->
                match command.Action with
                | ChangeTactics tactics ->
                    if String.IsNullOrWhiteSpace tactics.Formation then
                        Error(InvalidCommandRules "tactics formation must not be empty")
                    elif
                        not (Single.IsFinite tactics.DefensiveLine)
                        || tactics.DefensiveLine < 0.0f
                        || tactics.DefensiveLine > float32 Pitch.Length
                    then
                        Error(InvalidCommandRules "defensive line must be finite engine metres within the pitch length")
                    elif
                        [| tactics.PressIntensity
                           tactics.Width
                           tactics.Tempo
                           tactics.Directness
                           tactics.Mentality
                           tactics.PressTriggerZone |]
                        |> Array.exists (fun value -> not (Single.IsFinite value) || value < 0.0f || value > 1.0f)
                    then
                        Error(InvalidCommandRules "tactical intensities must be finite and within [0, 1]")
                    elif
                        tactics.Opposition
                        |> List.exists (fun instruction ->
                            (slotOfPlayer session.Input.Context (MatchWorld.oppOf side) instruction.Rival).IsNone)
                    then
                        Error(InvalidCommandPlayers "an opposition order names a player who is not in the other side")
                    elif
                        (tactics.Opposition |> List.distinctBy _.Rival).Length
                        <> tactics.Opposition.Length
                    then
                        Error(InvalidCommandRules "an opponent can be under one order at a time")
                    else
                        Ok()
                | RequestSubstitution(outgoing, incoming) ->
                    match
                        slotOfPlayer session.Input.Context side outgoing,
                        slotOfPlayer session.Input.Context side incoming
                    with
                    | Some outSlot, Some inSlot when outSlot <> inSlot ->
                        let team = MatchWorld.team session.World side

                        if
                            not (canGoOff team outSlot)
                            || not (isAvailableSubstitute (lineupFor session.Input.Context side) team inSlot incoming)
                        then
                            Error(
                                InvalidCommandPlayers "players are not an active outgoing and available incoming pair"
                            )
                        elif team.SubsUsed >= session.Input.Context.SubstitutionRules.MaxSubstitutions then
                            Error(InvalidCommandRules "the team's substitution limit has been reached")
                        else
                            Ok()
                    | _ -> Error(InvalidCommandPlayers "both substitution players must belong to the manager's team")

    let private applyTactics (team: TeamWorld) tick tactics =
        team.Tactics <- tactics

        let kind =
            if tactics.Mentality >= 0.75f then
                DirectiveKind.Attack
            elif tactics.Mentality <= 0.25f then
                DirectiveKind.Defend
            elif tactics.PressIntensity >= 0.75f then
                DirectiveKind.Press
            else
                DirectiveKind.Balanced

        team.Directive.Kind <- kind
        team.Directive.SinceTick <- tick
        team.Directive.Params.LineHeight <- tactics.DefensiveLine
        team.Directive.Params.PressIntensity <- tactics.PressIntensity
        team.Directive.Params.Width <- tactics.Width

    let private applyCommand (session: MatchSession) (command: MatchCommand) =
        let side = sideForManager session.Input command.Manager |> Option.get

        match command.Action with
        | ChangeTactics tactics ->
            applyTactics (MatchWorld.team session.World side) session.World.State.Tick tactics
            (MatchWorld.team session.World side).Proposals.Clear()
            (MatchWorld.team session.World side).PendingActions.Clear()

            session.Buffer.Events.Add
                { Tick = session.World.State.Tick
                  Data = EventData.TeamInstruction side }
        | RequestSubstitution(outgoing, incoming) ->
            session.Buffer.Events.Add
                { Tick = session.World.State.Tick
                  Data = EventData.SubstitutionRequested(outgoing, incoming) }

        if session.World.Observation.Enabled then
            let evidence =
                match command.Action with
                | ChangeTactics tactics -> TacticsEffective(command.Manager, command.Sequence, tactics)
                | RequestSubstitution _ -> CommandEffective(command.Manager, command.Sequence)

            let id =
                session.World.Observation.Record(session.World.State.Tick, ValueNone, evidence)

            match command.Action, id with
            | ChangeTactics _, ValueSome id ->
                session.World.Observation.Associate(
                    { Tick = session.World.State.Tick
                      Data = EventData.TeamInstruction side },
                    DecisionCause id
                )
            | _ -> ()

    let private validateMode mode =
        match mode with
        | MatchRunMode.Live policy when policy.WorkerSlice <= 0<tickDelta> ->
            Error(InvalidRunMode "Live worker slice must be positive")
        | MatchRunMode.Live policy when policy.PoseEvery <= 0<tickDelta> ->
            Error(InvalidRunMode "Live pose interval must be positive")
        | MatchRunMode.Live policy when policy.SemanticEvery <= 0<tickDelta> ->
            Error(InvalidRunMode "Live semantic interval must be positive")
        | MatchRunMode.Live policy when policy.BufferCapacity < 2 ->
            Error(InvalidRunMode "Live presentation capacity must be at least two")
        | MatchRunMode.Live policy when policy.PresentationDelay < TimeSpan.Zero ->
            Error(InvalidRunMode "Live presentation delay cannot be negative")
        | MatchRunMode.Archive interval when interval <= 0<tickDelta> ->
            Error(InvalidRunMode "Replay snapshot interval must be positive")
        | _ -> Ok()

    let create systems input mode : Result<MatchSession, MatchContractError> =
        match
            MatchInput.validate input, ConfigValidation.validateAll input.EffectiveConfig.Balance, validateMode mode
        with
        | Error errors, _, _ -> Error(InvalidMatchInput errors)
        | _, Error errors, _ -> Error(InvalidInputConfig errors)
        | _, _, Error error -> Error error
        | Ok(), Ok(), Ok() ->
            let input = MatchInput.snapshot input
            let context = input.Context

            let world = MatchFactory.create context

            let replayWriter =
                match mode with
                | MatchRunMode.Live _
                | MatchRunMode.Archive _ ->
                    let writer =
                        new Replay.ReplayWriter(
                            context.HomeLineup.Profiles |> Array.map _.Id,
                            context.AwayLineup.Profiles |> Array.map _.Id
                        )

                    writer.Append(Replay.capture world)
                    Some writer
                | MatchRunMode.Fast -> None

            let buffer =
                { Events = ResizeArray<MatchEvent>()
                  Flags = { EventFlags.Bits = 0UL }
                  Applied = ResizeArray<MatchEvent>() }

            let session: MatchSession =
                { Systems = ScheduleCompiler.compile systems
                  Input = input
                  Mode = mode
                  World = world
                  Buffer = buffer
                  Rng = Rng.ofSeed input.Seed
                  Pending = []
                  Commands = []
                  Events = ResizeArray<MatchEvent>()
                  ReplayWriter = replayWriter
                  AppliedOutput = Array.zeroCreate<MatchEvent> 256
                  MotionScratch = Array.zeroCreate<MotionEvidence> 256
                  ProducedEvents = ResizeArray<MatchEvent>()
                  ProducedPoses = ResizeArray<Replay.ReplaySnapshot>()
                  ProducedMotion = ResizeArray<MotionBoundary>()
                  MotionCursor = 1UL
                  Finished = None }

            match session.ReplayWriter with
            | Some writer ->
                match captureMotion session with
                | Ok boundary -> writer.AppendMotion boundary |> ignore
                | Error _ -> ()
            | None -> ()

            Ok session

    let receive command session : Result<unit, MatchContractError> =
        match session.Commands.Length >= maxCommands, validateCommand session command with
        | true, _ -> Error(CommandLimitExceeded maxCommands)
        | false, Error error -> Error error
        | false, Ok() ->
            match orderedCommands (session.Commands @ [ command ]) with
            | Error error -> Error error
            | Ok() ->
                session.Pending <- session.Pending @ [ command ]
                session.Commands <- session.Commands @ [ command ]

                Ok()

    let private advanceToCore publishOutput target session : Result<SessionAdvance, MatchContractError> =
        if session.World.State.Flow = MatchFlow.MatchEnded then
            Error SessionAlreadyFinished
        elif target < session.World.State.Tick then
            Error(InvalidAdvanceBoundary "target is earlier than the published frontier")
        elif target > maxTicks then
            Error(TickLimitExceeded maxTicks)
        else
            let produced = session.ProducedEvents
            let producedFrames = session.ProducedPoses
            let producedMotion = session.ProducedMotion
            produced.Clear()
            producedFrames.Clear()
            producedMotion.Clear()

            let context =
                { Ctx = session.Input.Context
                  Clock = SimulationClock.defaultClock }

            let mutable failure = None

            while session.World.State.Tick < target
                  && session.World.State.Flow <> MatchFlow.MatchEnded
                  && failure.IsNone do
                // Almost every tick has no pending command; partitioning the empty list still allocates.
                let due =
                    match session.Pending with
                    | [] -> []
                    | pending ->
                        let due, later =
                            pending |> List.partition (fun c -> c.EffectiveTick = session.World.State.Tick)

                        session.Pending <- later
                        due

                for command in due do
                    match validateCommand session command with
                    | Error error -> failure <- Some error
                    | Ok() -> applyCommand session command

                match failure with
                | Some _ -> ()
                | None ->
                    let struct (rng, _, appliedCount) =
                        Stepper.stepInto
                            session.Systems
                            context
                            session.Rng
                            session.World
                            session.Buffer
                            session.AppliedOutput

                    session.Rng <- rng

                    // Batch completion has no presentation reader; replay archives still require every boundary.
                    if publishOutput || session.ReplayWriter.IsSome then
                        match captureMotion session with
                        | Ok boundary ->
                            if publishOutput then
                                producedMotion.Add boundary

                            match session.ReplayWriter with
                            | Some writer ->
                                match writer.AppendMotion boundary with
                                | Ok() -> ()
                                | Error message -> failure <- Some(InvalidAdvanceBoundary message)
                            | None -> ()
                        | Error error -> failure <- Some error

                    for index = 0 to appliedCount - 1 do
                        let applied = session.AppliedOutput[index]
                        session.Events.Add applied

                        if publishOutput then
                            produced.Add applied

                    match session.Mode with
                    | MatchRunMode.Live policy when
                        publishOutput
                        && session.World.State.Tick % (int policy.PoseEvery * 1<subtick>) = 0<subtick>
                        ->
                        let frame = Replay.capture session.World
                        producedFrames.Add frame
                    | MatchRunMode.Archive interval when
                        session.World.State.Tick % (int interval * 1<subtick>) = 0<subtick>
                        ->
                        let frame = Replay.capture session.World
                        session.ReplayWriter.Value.Append frame

                        if publishOutput then
                            producedFrames.Add frame
                    | MatchRunMode.Fast
                    | MatchRunMode.Live _
                    | MatchRunMode.Archive _ -> ()

            match failure with
            | Some error -> Error error
            | None ->
                let toArray (items: ResizeArray<'T>) =
                    if items.Count = 0 then [||] else items.ToArray()

                Ok
                    { ReachedTick = session.World.State.Tick
                      Flow = session.World.State.Flow
                      Events = toArray produced
                      Poses = toArray producedFrames
                      Motion = toArray producedMotion }

    let advanceTo target session = advanceToCore true target session

    // A seek has no viewer to feed; in Live mode the motion journal is still drained into the session
    // archive, so the next published boundary continues it.
    let advanceSilentlyTo target session = advanceToCore false target session

    /// The evidence sequence the next published boundary starts at.
    let motionCursor (session: MatchSession) : uint64 = session.MotionCursor

    // Each side spins this many times for the other before blocking. Between two ticks the cognition thread
    // waits as long as a whole body tick; 200 spins blocked on most ticks (5,7 s a match) where 20000, still
    // milliseconds, keep the handoff off the kernel (5,3 s) and let a paused match sleep.
    let private cognitionSpin = 20000

    /// Gives this match's cognition a thread of its own, beside the body, with an explicit spin budget.
    let runCognitionOnOwnThreadWithSpin (spinIterations: int) (session: MatchSession) =
        if session.World.Cognition.Runner.IsNone then
            session.World.Cognition.Runner <- ValueSome(new CognitionThread(spinIterations) :> ICognitionRunner)
            session.World.Cognition.Lanes <- ValueSome(new CognitionThread(spinIterations) :> ICognitionRunner)
            session.World.Cognition.Planner <- ValueSome(new CognitionThread(spinIterations) :> ICognitionRunner)

    /// Gives this match's cognition a thread of its own, beside the body. Worth it for a match someone is
    /// waiting on; a season already fills every core with one match each, where it only adds handoffs. The
    /// match is the same either way.
    let runCognitionOnOwnThread (session: MatchSession) =
        runCognitionOnOwnThreadWithSpin cognitionSpin session

    /// Ends the cognition thread, if any. A finished match does this itself; an abandoned one must.
    let releaseCognition (session: MatchSession) =
        match session.World.Cognition.Runner with
        | ValueSome runner ->
            session.World.Cognition.Runner <- ValueNone
            runner.Dispose()
        | ValueNone -> ()

        match session.World.Cognition.Lanes with
        | ValueSome lanes ->
            session.World.Cognition.Lanes <- ValueNone
            lanes.Dispose()
        | ValueNone -> ()

        match session.World.Cognition.Planner with
        | ValueSome planner ->
            // A search still in flight must end before its thread does.
            if session.World.Cognition.Plan.Active then
                session.World.Cognition.Plan.Active <- false
                planner.Join()

            session.World.Cognition.Planner <- ValueNone
            planner.Dispose()
        | ValueNone -> ()

    let rec finish session : Result<MatchOutcome, MatchContractError> =
        match session.Finished with
        | Some outcome -> Ok outcome
        | None ->
            if session.World.State.Flow = MatchFlow.MatchEnded then
                releaseCognition session
                let events = List.ofSeq session.Events

                let outcome: MatchOutcome =
                    { Events = events
                      Final = session.World
                      Replay =
                        match session.Mode with
                        | MatchRunMode.Archive interval ->
                            if session.World.State.Tick % (int interval * 1<subtick>) <> 0<subtick> then
                                session.ReplayWriter.Value.Append(Replay.capture session.World)

                            Some(session.ReplayWriter.Value.Complete())
                        | MatchRunMode.Fast
                        | MatchRunMode.Live _ -> None
                      EventsHash = MatchOutcomeHash.eventsHash events }

                session.Finished <- Some outcome
                Ok outcome
            else
                match advanceToCore false maxTicks session with
                | Error error ->
                    releaseCognition session
                    Error error
                | Ok _ when session.World.State.Flow <> MatchFlow.MatchEnded ->
                    releaseCognition session
                    Error(TickLimitExceeded maxTicks)
                | Ok _ -> finish session

    let restore systems (input: MatchInput) (checkpoint: MatchCheckpoint) : Result<MatchSession, MatchContractError> =
        if checkpoint.Version <> checkpointVersion then
            Error(InvalidCheckpoint "checkpoint version is not supported")
        elif checkpoint.MatchId <> input.MatchId || checkpoint.Seed <> input.Seed then
            Error(InvalidCheckpoint "checkpoint does not belong to this match input")
        elif checkpoint.EngineVersion <> input.EngineVersion then
            Error(InvalidCheckpoint "checkpoint engine version does not match")
        elif checkpoint.Revision <> input.EffectiveConfig.Revision then
            Error(InvalidCheckpoint "checkpoint configuration revision does not match")
        elif checkpoint.InputHash <> MatchJob.inputHash input then
            Error(InvalidCheckpoint "checkpoint resolved football input does not match")
        elif
            not (
                AttackCheckpoint.validFor input.Context ClubSide.Home checkpoint.Frontier checkpoint.HomeAttack
                && AttackCheckpoint.validFor input.Context ClubSide.Away checkpoint.Frontier checkpoint.AwayAttack
            )
        then
            Error(InvalidCheckpoint "checkpoint attacking state violates input identities or configured bounds")
        else
            match create systems input checkpoint.Mode with
            | Error error -> Error error
            | Ok session ->
                let rec queue commands =
                    match commands with
                    | [] -> Ok()
                    | command :: rest ->
                        match receive command session with
                        | Error error -> Error error
                        | Ok() -> queue rest

                match queue checkpoint.Commands with
                | Error error -> Error(InvalidCheckpoint(sprintf "checkpoint command replay failed: %A" error))
                | Ok() ->
                    match advanceSilentlyTo checkpoint.Frontier session with
                    | Error error -> Error(InvalidCheckpoint(sprintf "checkpoint frontier replay failed: %A" error))
                    | Ok advance when advance.ReachedTick <> checkpoint.Frontier ->
                        Error(InvalidCheckpoint "checkpoint frontier could not be reached")
                    | Ok _ ->
                        // A silent replay drains no evidence, and the bounded journal may already have overwritten the
                        // records from the start: the next published boundary begins at the head, not at sequence 1.
                        session.MotionCursor <- session.World.Motion.NextSequence
                        let actualHash = MatchOutcomeHash.eventsHash (List.ofSeq session.Events)

                        if actualHash <> checkpoint.EventsHash then
                            Error(InvalidCheckpoint "checkpoint event hash differs after replay")
                        elif session.Pending <> checkpoint.Pending then
                            Error(InvalidCheckpoint "checkpoint pending command queue differs after replay")
                        elif session.Rng <> checkpoint.Rng then
                            Error(InvalidCheckpoint "checkpoint RNG differs after replay")
                        elif
                            DefensiveCheckpoint.snapshot session.World.Home <> checkpoint.HomeDefense
                            || DefensiveCheckpoint.snapshot session.World.Away <> checkpoint.AwayDefense
                        then
                            Error(InvalidCheckpoint "checkpoint defensive commitments differ after replay")
                        elif
                            CollectiveAttackState.snapshot session.World.Home.Attack
                            <> checkpoint.HomeAttack
                            || CollectiveAttackState.snapshot session.World.Away.Attack
                               <> checkpoint.AwayAttack
                        then
                            Error(InvalidCheckpoint "checkpoint attacking commitments or learner differ after replay")
                        else
                            Ok session
