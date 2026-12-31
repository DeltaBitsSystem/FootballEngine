namespace FootballEngine.Core.Match

open FootballEngine

open System
open System.IO

/// Indexed visual replay. The engine keeps authoritative values in World; this
/// format is only a presentation projection and therefore may quantize positions.
module Replay =

    [<Literal>]
    let private magic = 0x33525046

    [<Literal>]
    let formatVersion = 19

    [<Literal>]
    let blockSize = 32

    type ReplayMeta = { Version: int }

    /// The goal play is stopped for, from the moment the players start on it.
    [<Struct>]
    type ReplayGoal =
        {
            Since: int<subtick>
            Home: bool
            /// -1 for an own goal, which nobody on the side that benefits scored.
            Scorer: int
        }

    /// The active set-piece restart, carried so the viewer can choreograph natural player routines and camera framing.
    [<Struct>]
    type ReplayRestart =
        { Id: uint64
          Kind: byte
          Phase: byte
          Home: bool
          Executor: int
          Since: int<subtick>
          SpotX: float32
          SpotY: float32 }

    type ReplaySnapshot =
        {
            Tick: int<subtick>
            HomePlayerIds: PlayerId[]
            AwayPlayerIds: PlayerId[]
            HomeScore: int
            AwayScore: int
            Flow: byte
            BallX: float32
            BallY: float32
            BallZ: float32
            BallRadius: float32
            BallVx: float32
            BallVy: float32
            BallVz: float32
            BallSpinX: float32
            BallSpinY: float32
            BallSpinZ: float32
            BallOrientation: System.Numerics.Quaternion
            FootMotion: FootMotion option
            BallControlSide: sbyte
            BallController: int
            RefereeX: float32
            RefereeY: float32
            NearAssistantX: float32
            NearAssistantY: float32
            FarAssistantX: float32
            FarAssistantY: float32
            RefereeSignal: byte
            /// Body facing of the referee and the near and far assistants; the viewer draws them facing play.
            RefereeFacing: float32
            NearAssistantFacing: float32
            FarAssistantFacing: float32
            /// Pitch X direction the referee's signal points, toward the goal the awarded side attacks; 0 without one.
            RefereePoints: sbyte
            /// The player lying injured while play is stopped for him, or -1; the viewer frames him, not the ball.
            Down: int
            Goal: ReplayGoal voption
            Restart: ReplayRestart voption
            HomeX: float32[]
            HomeY: float32[]
            HomeZ: float32[]
            HomeVz: float32[]
            HomeVx: float32[]
            HomeVy: float32[]
            HomeFacing: float32[]
            HomeAngularVelocity: float32[]
            HomeAngularAcceleration: float32[]
            HomeTravelDistance: float32[]
            HomeCondition: float32[]
            HomeIntent: byte[]
            HomeRestartRole: byte[]
            HomeActive: bool[]
            AwayX: float32[]
            AwayY: float32[]
            AwayZ: float32[]
            AwayVz: float32[]
            AwayVx: float32[]
            AwayVy: float32[]
            AwayFacing: float32[]
            AwayAngularVelocity: float32[]
            AwayAngularAcceleration: float32[]
            AwayTravelDistance: float32[]
            AwayCondition: float32[]
            AwayIntent: byte[]
            AwayRestartRole: byte[]
            AwayActive: bool[]
        }

    type ReplaySection =
        { Kind: uint32
          Version: int
          Payload: byte[] }

    type ReplayData =
        { Snapshots: byte[]
          Count: int
          Meta: ReplayMeta
          HomeSlotCount: int
          AwaySlotCount: int
          HomePlayerIds: PlayerId[]
          AwayPlayerIds: PlayerId[]
          BlockOffsets: int[]
          Sections: ReplaySection[] }

    module Quantization =
        [<Literal>]
        let CentimetersPerMeter = 100.0f

        let quantizeCentimeters (meters: float32) : int16 =
            let rounded =
                Math.Round(float meters * float CentimetersPerMeter, MidpointRounding.AwayFromZero)

            if rounded < float Int16.MinValue || rounded > float Int16.MaxValue then
                raise (ArgumentOutOfRangeException(nameof meters, "visual position exceeds int16 centimetre range"))

            int16 rounded

        let dequantizeCentimeters (centimeters: int16) : float32 =
            float32 centimeters / CentimetersPerMeter

    module RefereeSignalCode =
        [<Literal>]
        let None = 0uy

        [<Literal>]
        let Whistle = 1uy

        let ofSetPieceKind kind =
            match kind with
            | SetPieceKind.KickOff -> 10uy
            | SetPieceKind.ThrowIn -> 11uy
            | SetPieceKind.Corner -> 12uy
            | SetPieceKind.GoalKick -> 13uy
            | SetPieceKind.FreeKick -> 14uy
            | SetPieceKind.Penalty -> 15uy
            | SetPieceKind.IndirectFreeKick -> 16uy
            | SetPieceKind.DroppedBall -> 17uy

    module RestartRoleCode =
        [<Literal>]
        let None = 0uy

        [<Literal>]
        let Executor = 1uy

        [<Literal>]
        let Receiver = 2uy

        [<Literal>]
        let ShortOption = 3uy

        [<Literal>]
        let Wall = 4uy

        [<Literal>]
        let Runner = 5uy

        [<Literal>]
        let Marker = 6uy

        [<Literal>]
        let Zonal = 7uy

        [<Literal>]
        let SecondBall = 8uy

        [<Literal>]
        let Support = 9uy

        [<Literal>]
        let Goalkeeper = 10uy

        [<Literal>]
        let RestDefence = 11uy

        let ofRole (role: RestartRole) : byte =
            match role with
            | RestartRole.Executor -> Executor
            | RestartRole.Receiver -> Receiver
            | RestartRole.ShortOption -> ShortOption
            | RestartRole.Wall -> Wall
            | RestartRole.Runner -> Runner
            | RestartRole.Decoy -> Runner
            | RestartRole.Marker _ -> Marker
            | RestartRole.ZonalDefender -> Zonal
            | RestartRole.PostGuard -> Zonal
            | RestartRole.Support -> Support
            | RestartRole.Goalkeeper -> Goalkeeper
            | RestartRole.RestDefence -> RestDefence

    let private restartKindByte (kind: SetPieceKind) : byte =
        match kind with
        | SetPieceKind.KickOff -> 0uy
        | SetPieceKind.ThrowIn -> 1uy
        | SetPieceKind.Corner -> 2uy
        | SetPieceKind.GoalKick -> 3uy
        | SetPieceKind.FreeKick -> 4uy
        | SetPieceKind.Penalty -> 5uy
        | SetPieceKind.IndirectFreeKick -> 6uy
        | SetPieceKind.DroppedBall -> 7uy

    let private restartPhaseByte (phase: RestartPhase) : byte =
        match phase with
        | RestartPhase.Awarded -> 0uy
        | RestartPhase.Positioning -> 1uy
        | RestartPhase.Authorized -> 2uy
        | RestartPhase.AwaitingContact
        | RestartPhase.Completed -> 3uy

    let private flowByte (flow: MatchFlow) : byte =
        match flow with
        | MatchFlow.PreMatch -> 0uy
        | MatchFlow.Live -> 0uy
        | MatchFlow.GoalPause _ -> 1uy
        | MatchFlow.VARReview _ -> 2uy
        | MatchFlow.InjuryPause _ -> 3uy
        | MatchFlow.Restart _ -> 4uy
        | MatchFlow.HalfTime _ -> 5uy
        | MatchFlow.ExtraTimeBreak _ -> 6uy
        | MatchFlow.FullTimeReview _ -> 7uy
        | MatchFlow.Shootout -> 8uy
        | MatchFlow.MatchEnded -> 9uy

    let capture (world: World) : ReplaySnapshot =
        let signal =
            match world.Officials.Signal with
            | RefereeSignal.NoSignal -> RefereeSignalCode.None
            | RefereeSignal.Whistle -> RefereeSignalCode.Whistle
            | RefereeSignal.RestartDirection(kind, _) -> RefereeSignalCode.ofSetPieceKind kind

        let controlSide, controller =
            match world.State.Ball.Control with
            | BallControl.Controlled(ClubSide.Home, player)
            | BallControl.Receiving(ClubSide.Home, player, _) ->
                let (PlayerId value) = player
                0y, value
            | BallControl.Controlled(ClubSide.Away, player)
            | BallControl.Receiving(ClubSide.Away, player, _) ->
                let (PlayerId value) = player
                1y, value
            | _ -> -1y, -1

        let ball = world.State.Ball

        let returning =
            match world.State.Flow, world.BallReturn with
            | MatchFlow.Restart { Phase = RestartPhase.Awarded | RestartPhase.Positioning }, ValueSome motion ->
                BallReturn.sample motion world.State.Tick
            | _ -> ValueNone

        let struct (position, spin, orientation) =
            match returning with
            | ValueSome at ->
                let radius = float ball.Radius

                struct ({ X = at.X * 1.0<meter>
                          Y = at.Y * 1.0<meter>
                          Z = at.Z * 1.0<meter>
                          Vx = at.Vx * 1.0<meterPerSecond>
                          Vy = at.Vy * 1.0<meterPerSecond>
                          Vz = at.Vz * 1.0<meterPerSecond> },
                        { X = -at.Vy / radius * 1.0<radianPerSecond>
                          Y = at.Vx / radius * 1.0<radianPerSecond>
                          Z = 0.0<radianPerSecond> },
                        System.Numerics.Quaternion.CreateFromAxisAngle(
                            System.Numerics.Vector3(float32 -at.HeadingY, float32 at.HeadingX, 0.0f),
                            float32 (at.Rolled / radius)
                        )
                        * ball.Orientation)
            | ValueNone ->
                // Presentation-only adjustments for stationary dead balls (world.State.Ball is untouched):
                // 1) Throw-in: once taker is settled on the touchline, hold the ball at mid-chest in his hands.
                // 2) Corner: offset the stationary ball 0.48 m inside the 1-yard corner arc so the flagpole never impales it.
                match world.State.Flow with
                | MatchFlow.Restart({ Kind = SetPieceKind.ThrowIn
                                      Phase = RestartPhase.Positioning | RestartPhase.Authorized
                                      Plan = Some plan } as r) when ball.FootMotion.IsNone ->
                    let team = MatchWorld.team world r.Side
                    let slot = Array.IndexOf(team.RosterIds, plan.Executor)

                    if slot >= 0 && slot < team.Frame.PosX.Length then
                        let ex = float team.Frame.PosX[slot]
                        let ey = float team.Frame.PosY[slot]
                        let dx = ex - float r.Spot.X
                        let dy = ey - float r.Spot.Y

                        if dx * dx + dy * dy < 1.8 then
                            let facing = float team.Frame.BodyFacing[slot]
                            let hx = ex + cos facing * 0.30
                            let hy = ey + sin facing * 0.30

                            struct ({ ball.Position with
                                        X = hx * 1.0<meter>
                                        Y = hy * 1.0<meter>
                                        Z = 1.15<meter> },
                                    ball.Spin,
                                    ball.Orientation)
                        else
                            struct (ball.Position, ball.Spin, ball.Orientation)
                    else
                        struct (ball.Position, ball.Spin, ball.Orientation)
                | MatchFlow.Restart({ Kind = SetPieceKind.Corner
                                      Phase = RestartPhase.Awarded | RestartPhase.Positioning | RestartPhase.Authorized } as r) when
                    ball.FootMotion.IsNone
                    && abs (float ball.Position.Vx) < 0.05
                    && abs (float ball.Position.Vy) < 0.05
                    ->
                    let sx = if float r.Spot.X >= 0.0 then 1.0 else -1.0
                    let sy = if float r.Spot.Y >= 0.0 then 1.0 else -1.0
                    // Place cleanly inside the 0.915 m quarter-circle arc and off the 45-degree flagpole sightline.
                    let cx = float r.Spot.X - sx * 0.60
                    let cy = float r.Spot.Y - sy * 0.36

                    struct ({ ball.Position with
                                X = cx * 1.0<meter>
                                Y = cy * 1.0<meter> },
                            ball.Spin,
                            ball.Orientation)
                | _ -> struct (ball.Position, ball.Spin, ball.Orientation)

        let homeRestartRole = Array.zeroCreate<byte> world.Home.RosterIds.Length
        let awayRestartRole = Array.zeroCreate<byte> world.Away.RosterIds.Length

        let restart =
            match world.State.Flow with
            | MatchFlow.Restart r ->
                let executor =
                    match r.Plan with
                    | Some plan ->
                        for target in plan.Targets do
                            let roster = (MatchWorld.team world target.Side).RosterIds

                            let roles =
                                if target.Side = ClubSide.Home then
                                    homeRestartRole
                                else
                                    awayRestartRole

                            let slot = Array.IndexOf(roster, target.Player)

                            if slot >= 0 && slot < roles.Length then
                                roles[slot] <- RestartRoleCode.ofRole target.Role

                        let (PlayerId value) = plan.Executor
                        value
                    | None -> -1

                let (RestartId rid) = r.Id

                ValueSome
                    { Id = rid
                      Kind = restartKindByte r.Kind
                      Phase = restartPhaseByte r.Phase
                      Home = (r.Side = ClubSide.Home)
                      Executor = executor
                      Since = r.AwardTick
                      SpotX = float32 r.Spot.X
                      SpotY = float32 r.Spot.Y }
            | _ -> ValueNone

        { Tick = world.State.Tick
          HomePlayerIds = Array.copy world.Home.RosterIds
          AwayPlayerIds = Array.copy world.Away.RosterIds
          HomeScore = world.State.HomeScore
          AwayScore = world.State.AwayScore
          Flow = flowByte world.State.Flow
          BallX = float32 position.X
          BallY = float32 position.Y
          BallZ = float32 position.Z
          BallRadius = float32 world.State.Ball.Radius
          BallVx = float32 position.Vx
          BallVy = float32 position.Vy
          BallVz = float32 position.Vz
          BallSpinX = float32 spin.X
          BallSpinY = float32 spin.Y
          BallSpinZ = float32 spin.Z
          BallOrientation = orientation
          FootMotion = world.State.Ball.FootMotion
          BallControlSide = controlSide
          BallController = controller
          RefereeX = float32 world.Officials.Referee.X
          RefereeY = float32 world.Officials.Referee.Y
          NearAssistantX = float32 world.Officials.NearAssistant.X
          NearAssistantY = float32 world.Officials.NearAssistant.Y
          FarAssistantX = float32 world.Officials.FarAssistant.X
          FarAssistantY = float32 world.Officials.FarAssistant.Y
          RefereeSignal = signal
          RefereeFacing = float32 world.Officials.Referee.Facing
          NearAssistantFacing = float32 world.Officials.NearAssistant.Facing
          FarAssistantFacing = float32 world.Officials.FarAssistant.Facing
          RefereePoints =
            match world.Officials.Signal with
            | RefereeSignal.RestartDirection(_, side) -> if MatchMath.goalX side > 0.0<meter> then 1y else -1y
            | _ -> 0y
          Down =
            match world.State.Flow with
            | MatchFlow.InjuryPause(_, ValueSome(PlayerId value), _) -> value
            | _ -> -1
          Goal =
            match world.State.Flow, world.Roam with
            | (MatchFlow.GoalPause _ | MatchFlow.VARReview _), ValueSome({ ScoringSide = ValueSome side } as roam) ->
                let scorer =
                    if roam.ScorerSlot >= 0 then
                        let (PlayerId value) = (MatchWorld.team world side).RosterIds[roam.ScorerSlot]
                        value
                    else
                        -1

                ValueSome
                    { Since = roam.Since
                      Home = (side = ClubSide.Home)
                      Scorer = scorer }
            | _ -> ValueNone
          Restart = restart
          HomeX = Array.copy world.Home.Frame.PosX
          HomeY = Array.copy world.Home.Frame.PosY
          HomeZ = Array.copy world.Home.Frame.PosZ
          HomeVz = Array.copy world.Home.Frame.VelZ
          HomeVx = Array.copy world.Home.Frame.VelX
          HomeVy = Array.copy world.Home.Frame.VelY
          HomeFacing = Array.copy world.Home.Frame.BodyFacing
          HomeAngularVelocity = Array.copy world.Home.Frame.BodyAngularVelocity
          HomeAngularAcceleration = Array.copy world.Home.Frame.BodyAngularAcceleration
          HomeTravelDistance = Array.copy world.Home.Frame.BodyTravelDistance
          HomeCondition = Array.copy world.Home.Frame.Condition
          HomeIntent = world.Home.Frame.Intent.Kind |> Array.map byte
          HomeRestartRole = homeRestartRole
          HomeActive = world.Home.Frame.Occupancy |> Array.map MatchWorld.isActiveSlot
          AwayX = Array.copy world.Away.Frame.PosX
          AwayY = Array.copy world.Away.Frame.PosY
          AwayZ = Array.copy world.Away.Frame.PosZ
          AwayVz = Array.copy world.Away.Frame.VelZ
          AwayVx = Array.copy world.Away.Frame.VelX
          AwayVy = Array.copy world.Away.Frame.VelY
          AwayFacing = Array.copy world.Away.Frame.BodyFacing
          AwayAngularVelocity = Array.copy world.Away.Frame.BodyAngularVelocity
          AwayAngularAcceleration = Array.copy world.Away.Frame.BodyAngularAcceleration
          AwayTravelDistance = Array.copy world.Away.Frame.BodyTravelDistance
          AwayCondition = Array.copy world.Away.Frame.Condition
          AwayIntent = world.Away.Frame.Intent.Kind |> Array.map byte
          AwayRestartRole = awayRestartRole
          AwayActive = world.Away.Frame.Occupancy |> Array.map MatchWorld.isActiveSlot }

    let private bitsetLength count = (count + 7) / 8

    let private writeBitset (writer: BinaryWriter) (values: bool[]) (count: int) =
        for byteIndex in 0 .. bitsetLength count - 1 do
            let mutable bits = 0uy

            for bit in 0..7 do
                let index = byteIndex * 8 + bit

                if index < count && values[index] then
                    bits <- bits ||| (1uy <<< bit)

            writer.Write bits

    let private readBitset (reader: BinaryReader) count =
        let values = Array.zeroCreate<bool> count

        for byteIndex in 0 .. bitsetLength count - 1 do
            let bits = reader.ReadByte()

            for bit in 0..7 do
                let index = byteIndex * 8 + bit

                if index < count then
                    values[index] <- (bits &&& (1uy <<< bit)) <> 0uy

        values

    let private writePosition (writer: BinaryWriter) (x: float32) (y: float32) =
        writer.Write(Quantization.quantizeCentimeters x)
        writer.Write(Quantization.quantizeCentimeters y)

    let private readPosition (reader: BinaryReader) =
        Quantization.dequantizeCentimeters (reader.ReadInt16()), Quantization.dequantizeCentimeters (reader.ReadInt16())

    let private writeVelocity (writer: BinaryWriter) (value: float32) =
        writer.Write(int16 (Math.Clamp(Math.Round(float value * 100.0), float Int16.MinValue, float Int16.MaxValue)))

    let private readVelocity (reader: BinaryReader) = float32 (reader.ReadInt16()) / 100.0f

    let private writeFootMotion (writer: BinaryWriter) (motion: FootMotion option) =
        writer.Write motion.IsSome

        match motion with
        | None -> ()
        | Some motion ->
            let (PlayerId actor) = motion.Actor
            writer.Write actor
            writer.Write(if motion.Foot = ContactFoot.Left then 0uy else 1uy)

            let kind, restart =
                match motion.Kind with
                | FootTouchKind.Carry -> 0uy, 0uy
                | FootTouchKind.Receive -> 1uy, 0uy
                | FootTouchKind.Kick StrikeKind.Pass -> 2uy, 0uy
                | FootTouchKind.Kick StrikeKind.Shot -> 3uy, 0uy
                | FootTouchKind.Kick StrikeKind.Cross -> 4uy, 0uy
                | FootTouchKind.Kick StrikeKind.Clearance -> 5uy, 0uy
                | FootTouchKind.Kick StrikeKind.Header -> 7uy, 0uy
                | FootTouchKind.Kick(StrikeKind.Restart kind) ->
                    let tag =
                        match kind with
                        | SetPieceKind.KickOff -> 0uy
                        | SetPieceKind.ThrowIn -> 1uy
                        | SetPieceKind.Corner -> 2uy
                        | SetPieceKind.GoalKick -> 3uy
                        | SetPieceKind.FreeKick -> 4uy
                        | SetPieceKind.Penalty -> 5uy
                        | SetPieceKind.IndirectFreeKick -> 6uy
                        | SetPieceKind.DroppedBall -> 7uy

                    6uy, tag

            writer.Write kind
            writer.Write restart

            writer.Write(
                match motion.Surface with
                | StrikeSurface.Inside -> 0uy
                | StrikeSurface.Instep -> 1uy
                | StrikeSurface.Outside -> 2uy
            )

            writer.Write(int motion.StartedAt)
            writer.Write(int motion.ContactAt)
            writer.Write(int motion.EndsAt)
            writer.Write(float32 motion.Point.X)
            writer.Write(float32 motion.Point.Y)
            writer.Write(float32 motion.Point.Z)
            writer.Write(float32 motion.BallCenter.X)
            writer.Write(float32 motion.BallCenter.Y)
            writer.Write(float32 motion.BallCenter.Z)

    let private readFootMotion (reader: BinaryReader) : FootMotion option =
        if not (reader.ReadBoolean()) then
            None
        else
            let actor = PlayerId(reader.ReadInt32())

            let foot =
                match reader.ReadByte() with
                | 0uy -> ContactFoot.Left
                | 1uy -> ContactFoot.Right
                | _ -> raise (InvalidDataException "Invalid contact foot in replay.")

            let kind, restart = reader.ReadByte(), reader.ReadByte()

            let kind =
                match kind with
                | 0uy -> FootTouchKind.Carry
                | 1uy -> FootTouchKind.Receive
                | 2uy -> FootTouchKind.Kick StrikeKind.Pass
                | 3uy -> FootTouchKind.Kick StrikeKind.Shot
                | 4uy -> FootTouchKind.Kick StrikeKind.Cross
                | 5uy -> FootTouchKind.Kick StrikeKind.Clearance
                | 7uy -> FootTouchKind.Kick StrikeKind.Header
                | 6uy ->
                    let restart =
                        match restart with
                        | 0uy -> SetPieceKind.KickOff
                        | 1uy -> SetPieceKind.ThrowIn
                        | 2uy -> SetPieceKind.Corner
                        | 3uy -> SetPieceKind.GoalKick
                        | 4uy -> SetPieceKind.FreeKick
                        | 5uy -> SetPieceKind.Penalty
                        | 6uy -> SetPieceKind.IndirectFreeKick
                        | 7uy -> SetPieceKind.DroppedBall
                        | _ -> raise (InvalidDataException "Invalid strike restart in replay.")

                    FootTouchKind.Kick(StrikeKind.Restart restart)
                | _ -> raise (InvalidDataException "Invalid contact kind in replay.")

            let surface =
                match reader.ReadByte() with
                | 0uy -> StrikeSurface.Inside
                | 1uy -> StrikeSurface.Instep
                | 2uy -> StrikeSurface.Outside
                | _ -> raise (InvalidDataException "Invalid strike surface in replay.")

            Some
                { Actor = actor
                  Foot = foot
                  Kind = kind
                  Surface = surface
                  StartedAt = reader.ReadInt32() * 1<subtick>
                  ContactAt = reader.ReadInt32() * 1<subtick>
                  EndsAt = reader.ReadInt32() * 1<subtick>
                  Point =
                    { X = float (reader.ReadSingle()) * 1.0<meter>
                      Y = float (reader.ReadSingle()) * 1.0<meter>
                      Z = float (reader.ReadSingle()) * 1.0<meter> }
                  BallCenter =
                    { X = float (reader.ReadSingle()) * 1.0<meter>
                      Y = float (reader.ReadSingle()) * 1.0<meter>
                      Z = float (reader.ReadSingle()) * 1.0<meter> } }

    let private writeSnapshot
        (writer: BinaryWriter)
        (homeSlotCount: int)
        (awaySlotCount: int)
        (snapshot: ReplaySnapshot)
        =
        if
            snapshot.HomeX.Length <> homeSlotCount
            || snapshot.HomePlayerIds.Length <> homeSlotCount
            || snapshot.HomeY.Length <> homeSlotCount
            || snapshot.HomeZ.Length <> homeSlotCount
            || snapshot.HomeVz.Length <> homeSlotCount
            || snapshot.HomeVx.Length <> homeSlotCount
            || snapshot.HomeVy.Length <> homeSlotCount
            || snapshot.HomeFacing.Length <> homeSlotCount
            || snapshot.HomeAngularVelocity.Length <> homeSlotCount
            || snapshot.HomeAngularAcceleration.Length <> homeSlotCount
            || snapshot.HomeTravelDistance.Length <> homeSlotCount
            || snapshot.HomeCondition.Length <> homeSlotCount
            || snapshot.HomeIntent.Length <> homeSlotCount
            || snapshot.HomeRestartRole.Length <> homeSlotCount
            || snapshot.HomeActive.Length <> homeSlotCount
            || snapshot.AwayX.Length <> awaySlotCount
            || snapshot.AwayPlayerIds.Length <> awaySlotCount
            || snapshot.AwayY.Length <> awaySlotCount
            || snapshot.AwayZ.Length <> awaySlotCount
            || snapshot.AwayVz.Length <> awaySlotCount
            || snapshot.AwayVx.Length <> awaySlotCount
            || snapshot.AwayVy.Length <> awaySlotCount
            || snapshot.AwayFacing.Length <> awaySlotCount
            || snapshot.AwayAngularVelocity.Length <> awaySlotCount
            || snapshot.AwayAngularAcceleration.Length <> awaySlotCount
            || snapshot.AwayTravelDistance.Length <> awaySlotCount
            || snapshot.AwayCondition.Length <> awaySlotCount
            || snapshot.AwayIntent.Length <> awaySlotCount
            || snapshot.AwayRestartRole.Length <> awaySlotCount
            || snapshot.AwayActive.Length <> awaySlotCount
        then
            invalidArg "snapshot" "replay snapshot cardinality differs from its header"

        writer.Write(int snapshot.Tick)
        writer.Write snapshot.HomeScore
        writer.Write snapshot.AwayScore
        writer.Write snapshot.Flow
        writer.Write(Quantization.quantizeCentimeters snapshot.BallX)
        writer.Write(Quantization.quantizeCentimeters snapshot.BallY)
        writer.Write(Quantization.quantizeCentimeters snapshot.BallZ)
        writer.Write snapshot.BallRadius
        writeVelocity writer snapshot.BallVx
        writeVelocity writer snapshot.BallVy
        writeVelocity writer snapshot.BallVz
        writer.Write snapshot.BallSpinX
        writer.Write snapshot.BallSpinY
        writer.Write snapshot.BallSpinZ
        writer.Write snapshot.BallOrientation.X
        writer.Write snapshot.BallOrientation.Y
        writer.Write snapshot.BallOrientation.Z
        writer.Write snapshot.BallOrientation.W
        writeFootMotion writer snapshot.FootMotion
        writer.Write snapshot.BallControlSide
        writer.Write snapshot.BallController
        writePosition writer snapshot.RefereeX snapshot.RefereeY
        writePosition writer snapshot.NearAssistantX snapshot.NearAssistantY
        writePosition writer snapshot.FarAssistantX snapshot.FarAssistantY
        writer.Write snapshot.RefereeSignal
        writer.Write snapshot.RefereeFacing
        writer.Write snapshot.NearAssistantFacing
        writer.Write snapshot.FarAssistantFacing
        writer.Write snapshot.RefereePoints
        writer.Write snapshot.Down
        writer.Write snapshot.Goal.IsSome

        match snapshot.Goal with
        | ValueSome goal ->
            writer.Write(int goal.Since)
            writer.Write goal.Home
            writer.Write goal.Scorer
        | ValueNone -> ()

        writer.Write snapshot.Restart.IsSome

        match snapshot.Restart with
        | ValueSome restart ->
            writer.Write restart.Id
            writer.Write restart.Kind
            writer.Write restart.Phase
            writer.Write restart.Home
            writer.Write restart.Executor
            writer.Write(int restart.Since)
            writePosition writer restart.SpotX restart.SpotY
        | ValueNone -> ()

        for i in 0 .. homeSlotCount - 1 do
            writePosition writer snapshot.HomeX[i] snapshot.HomeY[i]
            writer.Write(Quantization.quantizeCentimeters snapshot.HomeZ[i])
            writeVelocity writer snapshot.HomeVz[i]
            writeVelocity writer snapshot.HomeVx[i]
            writeVelocity writer snapshot.HomeVy[i]
            writer.Write snapshot.HomeFacing[i]
            writer.Write snapshot.HomeAngularVelocity[i]
            writer.Write snapshot.HomeAngularAcceleration[i]
            writer.Write snapshot.HomeTravelDistance[i]
            writer.Write snapshot.HomeCondition[i]
            writer.Write snapshot.HomeIntent[i]

        for i in 0 .. awaySlotCount - 1 do
            writePosition writer snapshot.AwayX[i] snapshot.AwayY[i]
            writer.Write(Quantization.quantizeCentimeters snapshot.AwayZ[i])
            writeVelocity writer snapshot.AwayVz[i]
            writeVelocity writer snapshot.AwayVx[i]
            writeVelocity writer snapshot.AwayVy[i]
            writer.Write snapshot.AwayFacing[i]
            writer.Write snapshot.AwayAngularVelocity[i]
            writer.Write snapshot.AwayAngularAcceleration[i]
            writer.Write snapshot.AwayTravelDistance[i]
            writer.Write snapshot.AwayCondition[i]
            writer.Write snapshot.AwayIntent[i]

        writeBitset writer snapshot.HomeActive homeSlotCount
        writeBitset writer snapshot.AwayActive awaySlotCount

        if snapshot.Restart.IsSome then
            for i in 0 .. homeSlotCount - 1 do
                writer.Write snapshot.HomeRestartRole[i]

            for i in 0 .. awaySlotCount - 1 do
                writer.Write snapshot.AwayRestartRole[i]

    type ReplayWriter(homeRoster: PlayerId array, awayRoster: PlayerId array) =
        let homePlayerIds = Array.copy homeRoster
        let awayPlayerIds = Array.copy awayRoster
        let homeSlotCount = homePlayerIds.Length
        let awaySlotCount = awayPlayerIds.Length
        let frames = new MemoryStream()
        let blockOffsets = ResizeArray<int>()
        let motion = new MotionTrack.Writer()
        let mutable count = 0
        let mutable completed: ReplayData option = None

        do
            if Array.distinct homePlayerIds |> Array.length <> homeSlotCount then
                invalidArg "homeRoster" "replay home roster player IDs must be unique"

            if Array.distinct awayPlayerIds |> Array.length <> awaySlotCount then
                invalidArg "awayRoster" "replay away roster player IDs must be unique"

        member _.Append(snapshot: ReplaySnapshot) =
            if completed.IsSome then
                invalidOp "replay writer is already complete"

            if
                snapshot.HomePlayerIds <> homePlayerIds
                || snapshot.AwayPlayerIds <> awayPlayerIds
            then
                invalidArg "snapshot" "replay roster identity changed within a match"

            if count % blockSize = 0 then
                blockOffsets.Add(int frames.Position)

            use writer = new BinaryWriter(frames, Text.Encoding.UTF8, true)
            writeSnapshot writer homeSlotCount awaySlotCount snapshot
            writer.Flush()
            count <- count + 1

        member _.AppendMotion(boundary: MotionBoundary) = motion.Append boundary
        member _.ReadMotionBlock(tick: int<subtick>) = motion.ReadBlock tick

        member _.Complete() : ReplayData =
            match completed with
            | Some data -> data
            | None ->
                let frameBytes = frames.ToArray()

                let headerSize =
                    7 * sizeof<int>
                    + (homeSlotCount + awaySlotCount) * sizeof<int>
                    + blockOffsets.Count * sizeof<int>

                use output = new MemoryStream(headerSize + frameBytes.Length)
                use writer = new BinaryWriter(output)
                writer.Write magic
                writer.Write formatVersion
                writer.Write count
                writer.Write homeSlotCount
                writer.Write awaySlotCount
                writer.Write blockSize
                writer.Write blockOffsets.Count

                for PlayerId playerId in homePlayerIds do
                    writer.Write playerId

                for PlayerId playerId in awayPlayerIds do
                    writer.Write playerId

                let absoluteOffsets =
                    blockOffsets |> Seq.map (fun offset -> headerSize + offset) |> Array.ofSeq

                for offset in absoluteOffsets do
                    writer.Write offset

                writer.Write frameBytes
                writer.Flush()
                let bytes = output.ToArray()
                frames.Dispose()

                let data =
                    { Snapshots = bytes
                      Count = count
                      Meta = { Version = formatVersion }
                      HomeSlotCount = homeSlotCount
                      AwaySlotCount = awaySlotCount
                      HomePlayerIds = homePlayerIds
                      AwayPlayerIds = awayPlayerIds
                      BlockOffsets = absoluteOffsets
                      Sections =
                        [| { Kind = 1u
                             Version = 1
                             Payload = motion.Complete() } |] }

                completed <- Some data
                data

        interface IDisposable with
            member _.Dispose() =
                frames.Dispose()
                (motion :> IDisposable).Dispose()

    let write (snapshots: ReplaySnapshot list) : ReplayData =
        let homeRoster =
            snapshots
            |> List.tryHead
            |> Option.map _.HomePlayerIds
            |> Option.defaultValue [||]

        let awayRoster =
            snapshots
            |> List.tryHead
            |> Option.map _.AwayPlayerIds
            |> Option.defaultValue [||]

        let writer = new ReplayWriter(homeRoster, awayRoster)

        for snapshot in snapshots do
            writer.Append snapshot

        writer.Complete()

    let private readHeader (data: ReplayData) =
        use stream = new MemoryStream(data.Snapshots, false)
        use reader = new BinaryReader(stream)

        if reader.ReadInt32() <> magic then
            invalidArg "data" "replay magic does not match"

        if reader.ReadInt32() <> formatVersion then
            invalidArg "data" "replay format version is not supported"

        let count = reader.ReadInt32()
        let homeCount = reader.ReadInt32()
        let awayCount = reader.ReadInt32()
        let storedBlockSize = reader.ReadInt32()
        let blockCount = reader.ReadInt32()

        if
            count < 0
            || homeCount < 0
            || awayCount < 0
            || storedBlockSize <> blockSize
            || blockCount < 0
            || (int64 homeCount + int64 awayCount + int64 blockCount) * int64 sizeof<int> > reader.BaseStream.Length
                                                                                            - reader.BaseStream.Position
        then
            invalidArg "data" "replay header contains invalid cardinalities"

        let homePlayerIds = Array.init homeCount (fun _ -> PlayerId(reader.ReadInt32()))
        let awayPlayerIds = Array.init awayCount (fun _ -> PlayerId(reader.ReadInt32()))

        if
            data.Meta.Version <> formatVersion
            || count <> data.Count
            || homeCount <> data.HomeSlotCount
            || awayCount <> data.AwaySlotCount
            || homePlayerIds <> data.HomePlayerIds
            || awayPlayerIds <> data.AwayPlayerIds
            || Array.distinct homePlayerIds |> Array.length <> homeCount
            || Array.distinct awayPlayerIds |> Array.length <> awayCount
            || blockCount <> data.BlockOffsets.Length
        then
            invalidArg "data" "replay metadata does not match its header"

        let offsets = Array.init blockCount (fun _ -> reader.ReadInt32())

        let expectedBlockCount =
            count / blockSize + (if count % blockSize = 0 then 0 else 1)

        if
            blockCount <> expectedBlockCount
            || offsets
               |> Array.mapi (fun index offset -> index = 0 || offset > offsets.[index - 1])
               |> Array.exists not
            || offsets
               |> Array.exists (fun offset ->
                   int64 offset < reader.BaseStream.Position
                   || int64 offset >= int64 data.Snapshots.Length)
        then
            invalidArg "data" "replay frame index is invalid"

        if offsets <> data.BlockOffsets then
            invalidArg "data" "replay index does not match its header"

        count, homePlayerIds, awayPlayerIds, offsets

    let private readFrameFrom
        (reader: BinaryReader)
        (homePlayerIds: PlayerId[])
        (awayPlayerIds: PlayerId[])
        : ReplaySnapshot =
        let tick = reader.ReadInt32() * 1<subtick>
        let homeScore = reader.ReadInt32()
        let awayScore = reader.ReadInt32()
        let flow = reader.ReadByte()
        let ballX = Quantization.dequantizeCentimeters (reader.ReadInt16())
        let ballY = Quantization.dequantizeCentimeters (reader.ReadInt16())
        let ballZ = Quantization.dequantizeCentimeters (reader.ReadInt16())
        let ballRadius = reader.ReadSingle()
        let ballVx = readVelocity reader
        let ballVy = readVelocity reader
        let ballVz = readVelocity reader
        let ballSpinX = reader.ReadSingle()
        let ballSpinY = reader.ReadSingle()
        let ballSpinZ = reader.ReadSingle()

        let ballOrientation =
            System.Numerics.Quaternion(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle()
            )

        let footMotion = readFootMotion reader
        let ballControlSide = reader.ReadSByte()
        let ballController = reader.ReadInt32()
        let refereeX, refereeY = readPosition reader
        let nearAssistantX, nearAssistantY = readPosition reader
        let farAssistantX, farAssistantY = readPosition reader
        let refereeSignal = reader.ReadByte()
        let refereeFacing = reader.ReadSingle()
        let nearAssistantFacing = reader.ReadSingle()
        let farAssistantFacing = reader.ReadSingle()
        let refereePoints = reader.ReadSByte()
        let down = reader.ReadInt32()

        let goal =
            if reader.ReadBoolean() then
                let since = reader.ReadInt32()
                let home = reader.ReadBoolean()

                ValueSome
                    { Since = since * 1<subtick>
                      Home = home
                      Scorer = reader.ReadInt32() }
            else
                ValueNone

        let restart =
            if reader.ReadBoolean() then
                let id = reader.ReadUInt64()
                let kind = reader.ReadByte()
                let phase = reader.ReadByte()
                let home = reader.ReadBoolean()
                let executor = reader.ReadInt32()
                let since = reader.ReadInt32() * 1<subtick>
                let spotX, spotY = readPosition reader

                ValueSome
                    { Id = id
                      Kind = kind
                      Phase = phase
                      Home = home
                      Executor = executor
                      Since = since
                      SpotX = spotX
                      SpotY = spotY }
            else
                ValueNone

        let homeCount = homePlayerIds.Length
        let awayCount = awayPlayerIds.Length
        let homeX = Array.zeroCreate<float32> homeCount
        let homeY = Array.zeroCreate<float32> homeCount
        let homeZ = Array.zeroCreate<float32> homeCount
        let homeVz = Array.zeroCreate<float32> homeCount
        let homeVx = Array.zeroCreate<float32> homeCount
        let homeVy = Array.zeroCreate<float32> homeCount
        let homeFacing = Array.zeroCreate<float32> homeCount
        let homeAngularVelocity = Array.zeroCreate<float32> homeCount
        let homeAngularAcceleration = Array.zeroCreate<float32> homeCount
        let homeTravelDistance = Array.zeroCreate<float32> homeCount
        let homeCondition = Array.zeroCreate<float32> homeCount
        let homeIntent = Array.zeroCreate<byte> homeCount
        let awayX = Array.zeroCreate<float32> awayCount
        let awayY = Array.zeroCreate<float32> awayCount
        let awayZ = Array.zeroCreate<float32> awayCount
        let awayVz = Array.zeroCreate<float32> awayCount
        let awayVx = Array.zeroCreate<float32> awayCount
        let awayVy = Array.zeroCreate<float32> awayCount
        let awayFacing = Array.zeroCreate<float32> awayCount
        let awayAngularVelocity = Array.zeroCreate<float32> awayCount
        let awayAngularAcceleration = Array.zeroCreate<float32> awayCount
        let awayTravelDistance = Array.zeroCreate<float32> awayCount
        let awayCondition = Array.zeroCreate<float32> awayCount
        let awayIntent = Array.zeroCreate<byte> awayCount

        for i in 0 .. homeCount - 1 do
            let x, y = readPosition reader
            homeX[i] <- x
            homeY[i] <- y
            homeZ[i] <- Quantization.dequantizeCentimeters (reader.ReadInt16())
            homeVz[i] <- readVelocity reader
            homeVx[i] <- readVelocity reader
            homeVy[i] <- readVelocity reader
            homeFacing[i] <- reader.ReadSingle()
            homeAngularVelocity[i] <- reader.ReadSingle()
            homeAngularAcceleration[i] <- reader.ReadSingle()
            homeTravelDistance[i] <- reader.ReadSingle()
            homeCondition[i] <- reader.ReadSingle()
            homeIntent[i] <- reader.ReadByte()

        for i in 0 .. awayCount - 1 do
            let x, y = readPosition reader
            awayX[i] <- x
            awayY[i] <- y
            awayZ[i] <- Quantization.dequantizeCentimeters (reader.ReadInt16())
            awayVz[i] <- readVelocity reader
            awayVx[i] <- readVelocity reader
            awayVy[i] <- readVelocity reader
            awayFacing[i] <- reader.ReadSingle()
            awayAngularVelocity[i] <- reader.ReadSingle()
            awayAngularAcceleration[i] <- reader.ReadSingle()
            awayTravelDistance[i] <- reader.ReadSingle()
            awayCondition[i] <- reader.ReadSingle()
            awayIntent[i] <- reader.ReadByte()

        let homeActive = readBitset reader homeCount
        let awayActive = readBitset reader awayCount
        let homeRestartRole = Array.zeroCreate<byte> homeCount
        let awayRestartRole = Array.zeroCreate<byte> awayCount

        if restart.IsSome then
            for i in 0 .. homeCount - 1 do
                homeRestartRole[i] <- reader.ReadByte()

            for i in 0 .. awayCount - 1 do
                awayRestartRole[i] <- reader.ReadByte()

        { Tick = tick
          HomePlayerIds = Array.copy homePlayerIds
          AwayPlayerIds = Array.copy awayPlayerIds
          HomeScore = homeScore
          AwayScore = awayScore
          Flow = flow
          BallX = ballX
          BallY = ballY
          BallZ = ballZ
          BallRadius = ballRadius
          BallVx = ballVx
          BallVy = ballVy
          BallVz = ballVz
          BallSpinX = ballSpinX
          BallSpinY = ballSpinY
          BallSpinZ = ballSpinZ
          BallOrientation = ballOrientation
          FootMotion = footMotion
          BallControlSide = ballControlSide
          BallController = ballController
          RefereeX = refereeX
          RefereeY = refereeY
          NearAssistantX = nearAssistantX
          NearAssistantY = nearAssistantY
          FarAssistantX = farAssistantX
          FarAssistantY = farAssistantY
          RefereeSignal = refereeSignal
          RefereeFacing = refereeFacing
          NearAssistantFacing = nearAssistantFacing
          FarAssistantFacing = farAssistantFacing
          RefereePoints = refereePoints
          Down = down
          Goal = goal
          Restart = restart
          HomeX = homeX
          HomeY = homeY
          HomeZ = homeZ
          HomeVz = homeVz
          HomeVx = homeVx
          HomeVy = homeVy
          HomeFacing = homeFacing
          HomeAngularVelocity = homeAngularVelocity
          HomeAngularAcceleration = homeAngularAcceleration
          HomeTravelDistance = homeTravelDistance
          HomeCondition = homeCondition
          HomeIntent = homeIntent
          HomeRestartRole = homeRestartRole
          HomeActive = homeActive
          AwayX = awayX
          AwayY = awayY
          AwayZ = awayZ
          AwayVz = awayVz
          AwayVx = awayVx
          AwayVy = awayVy
          AwayFacing = awayFacing
          AwayAngularVelocity = awayAngularVelocity
          AwayAngularAcceleration = awayAngularAcceleration
          AwayTravelDistance = awayTravelDistance
          AwayCondition = awayCondition
          AwayIntent = awayIntent
          AwayRestartRole = awayRestartRole
          AwayActive = awayActive }

    let readFrame (data: ReplayData) (index: int) : ReplaySnapshot =
        let count, homePlayerIds, awayPlayerIds, offsets = readHeader data

        if index < 0 || index >= count then
            invalidArg "index" "replay frame index is outside the replay"

        let block = index / blockSize
        use stream = new MemoryStream(data.Snapshots, false)
        use reader = new BinaryReader(stream)
        stream.Position <- int64 offsets[block]

        let mutable frame: ReplaySnapshot option = None

        for _ in block * blockSize .. index do
            frame <- Some(readFrameFrom reader homePlayerIds awayPlayerIds)

        frame.Value

    /// Lazy indexed access. Consumers that need a single frame should use
    /// readFrame/readPair; this function never materializes the complete replay.
    let read (data: ReplayData) : seq<ReplaySnapshot> =
        seq {
            for index in 0 .. data.Count - 1 do
                yield readFrame data index
        }
