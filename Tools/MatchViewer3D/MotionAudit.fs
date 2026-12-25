namespace FootballEngine.MatchViewer3D.Probe

open FootballEngine

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Numerics
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D

/// Every player of a stretch of real play, posed at display rate and written as tables, to show how
/// often a defect happens and what the players were doing when it did. `motion_audit_report.py` scores them.
module MotionAudit =
    let private displayHz = 60.0

    let private require =
        function
        | Ok value -> value
        | Error error -> failwithf "motion audit failed: %A" error

    /// Shares of body mass carried at the named joints, enough to say which way the body leans.
    let private masses =
        [| "pelvis", 0.30f
           "chest", 0.34f
           "head", 0.08f
           "shin.L", 0.12f
           "shin.R", 0.12f
           "forearm.L", 0.02f
           "forearm.R", 0.02f |]

    let run (directory: string) (fromSecond: int) (seconds: int) (seed: uint64) =
        Directory.CreateDirectory directory |> ignore
        let config = AnimationConfig.defaultConfig
        let assets = Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")
        let character = CharacterAsset.load (Path.Combine(assets, "player.glb")) |> require
        let rig = character.Rig

        let database =
            MotionDatabase.load (Path.Combine(assets, "motion-db.bin"))
            |> Result.mapError string
            |> require

        let matcher =
            MotionMatcher.Create(database, rig, config, MatchingConfig.defaultConfig)
            |> require

        // The matcher appends its mirrored action clips, so a pose's clip number indexes this extended list.
        let extended =
            MotionFeatures.withMirroredActions database rig MatchingConfig.defaultConfig.MirrorFamilies
            |> require

        let clips = extended.Clips

        File.WriteAllLines(
            Path.Combine(directory, "strikes.csv"),
            [| "clip,family,foot,speed,left,ahead"
               for strike in matcher.Features.Strikes do
                   FormattableString.Invariant
                       $"{clips[strike.Clip].Name},{strike.Family},{strike.Foot},{strike.FootSpeed:F2},{strike.Approach.X:F2},{strike.Approach.Y:F2}" |]
        )

        let identity =
            { PlannerVersion = MotionIdentity.plannerVersion
              ConfigHash = MotionIdentity.configHash config
              RigHash = rig.Hash
              ProfileHash = "motion-audit"
              TrackId = seed }

        let runtime = MotionRuntime(config, identity)

        let input =
            { MatchId = seed
              Context = TestBuilders.defaultCtx ()
              Seed = seed
              EffectiveConfig = EffectiveConfig.defaultConfig
              EngineVersion = "motion-audit" }

        let session =
            MatchSession.create Scheduler.systems input MatchRunMode.Fast |> require

        let node name = Array.IndexOf(rig.Names, name)
        let weights = masses |> Array.map (fun (name, share) -> struct (node name, share))
        let headJoint = Array.IndexOf(rig.JointNodes, rig.Head)
        let chestJoint = Array.IndexOf(rig.JointNodes, node "chest")
        let scratch = PoseScratch rig
        let driven = MotionFeatures.drivenNodes extended rig
        let clipLocal = Array.zeroCreate<RigLocalPose> rig.Bind.Length
        let clipWorld = Array.create rig.Bind.Length Matrix4x4.Identity
        let palette = Array.create rig.JointNodes.Length Matrix4x4.Identity
        let joints = Dictionary<PlayerId, Vector3[]>()
        let velocities = Dictionary<PlayerId, Vector3[]>()
        let previous = Dictionary<int, MotionBoundary>()
        let balls = Dictionary<int, Vector3>()

        // The viewer shows the match this far behind the engine, and the matcher reads ahead by as much.
        let delay =
            int (
                LiveExecutionPolicy.defaultPolicy.PresentationDelay.TotalSeconds
                / float config.TickSeconds
            )

        let dt = float32 (1.0 / displayHz)
        let ticksPerFrame = float (1.0f / config.TickSeconds) / displayHz
        let first = float (fromSecond * 40)
        let last = float ((fromSecond + seconds) * 40)
        use poses = new StreamWriter(Path.Combine(directory, "poses.csv"))
        use ball = new StreamWriter(Path.Combine(directory, "ball.csv"))
        use tasks = new StreamWriter(Path.Combine(directory, "tasks.csv"))

        poses.WriteLine
            "t,actor,speed,course,turn,along,across,clip,rate,switched,groundL,groundR,lowL,lowR,slideL,slideR,body,taskL,taskR,worst,joint,headYaw,headPitch,chestYaw,ballYaw,ballDist,leanAlong,leanAcross,frame,facing,heelLx,heelLy,heelLz,ballLx,ballLy,ballLz,heelRx,heelRy,heelRz,ballRx,ballRy,ballRz,px,pz,hips,chestPitch,clipHips,clipChestPitch"

        ball.WriteLine "tick,x,y,z,vx,vy,vz,sx,sy,sz,control,touch,flow"
        tasks.WriteLine "tick,actor,family,effector,phase,task,available,start,commit,ends,px,py,pz,bx,by,bz,out,in"

        let number (value: float32) =
            value.ToString("0.####", CultureInfo.InvariantCulture)

        let sample (actor: PlayerId) (ticks: float) =
            let tick = int (floor ticks)
            let fraction = float32 (ticks - floor ticks)

            let find at =
                previous[at].Roots |> Array.tryFind (fun root -> root.Actor = actor)

            match find (tick - 1), find tick, find (tick + 1) with
            | Some before, Some a, Some b ->
                let time = MotionTime.ofTicks ticks

                match runtime.TryPlan(actor, time) |> require with
                | ValueSome plan ->
                    let root = MotionInput.vector (Vector3.Lerp(a.Position, b.Position, fraction))

                    let yaw =
                        MotionInput.facing (
                            a.Facing + MathF.IEEERemainder(b.Facing - a.Facing, 2.0f * MathF.PI) * fraction
                        )

                    match
                        matcher.Evaluate(runtime :> IMotionPlanSource, plan, time, root, yaw, scratch, palette, 0)
                    with
                    | ValueSome pose ->
                        let rotation = Matrix4x4.CreateRotationY yaw

                        let toWorld (local: Vector3) =
                            Vector3.Transform(local, rotation) + root

                        let now =
                            Array.init rig.JointNodes.Length (fun joint ->
                                toWorld scratch.World[rig.JointNodes[joint]].Translation)

                        let mutable worst, worstJoint = 0.0f, -1
                        let slide = [| 0.0f; 0.0f |]

                        match joints.TryGetValue actor with
                        | true, old ->
                            let speed = Array.init now.Length (fun joint -> (now[joint] - old[joint]) / dt)

                            match velocities.TryGetValue actor with
                            | true, oldSpeed ->
                                for joint = 0 to now.Length - 1 do
                                    let value = (speed[joint] - oldSpeed[joint]).Length() / dt

                                    if value > worst then
                                        worst <- value
                                        worstJoint <- joint
                            | _ -> ()

                            for foot, name in [ 0, "toe.L"; 1, "toe.R" ] do
                                let joint = Array.IndexOf(rig.JointNodes, node name)
                                slide[foot] <- Vector2(speed[joint].X, speed[joint].Z).Length()

                            velocities[actor] <- speed
                        | _ -> ()

                        joints[actor] <- now

                        // Height of the lowest of the sole's three points, whichever part of the boot is down.
                        let low (leg: RigLimb) =
                            let ankle = scratch.World[leg.End]
                            let at (offset: Vector3) = Vector3.Transform(offset, ankle).Y
                            min (at leg.Socket) (at leg.BallSocket)

                        let forwardIn (world: Matrix4x4[]) joint =
                            Vector3.TransformNormal(
                                Vector3.UnitZ,
                                rig.InverseBind[joint] * world[rig.JointNodes[joint]]
                            )

                        let forward joint = forwardIn scratch.World joint

                        // The clip as it was recorded, to tell what it brings from what the solve makes of it.
                        MotionFeatures.framePose extended rig driven 1.0f (int pose.Frame) clipLocal
                        MotionFeatures.forward rig clipLocal clipWorld

                        let pitch (direction: Vector3) =
                            MathF.Asin(Math.Clamp(-direction.Y, -1.0f, 1.0f))

                        let head, chest = forward headJoint, forward chestJoint
                        let mutable centre = Vector3.Zero

                        for struct (index, share) in weights do
                            centre <- centre + scratch.World[index].Translation * share

                        let velocity = MotionInput.vector a.Velocity
                        let local = Vector3.TransformNormal(velocity, Matrix4x4.CreateRotationY -yaw)

                        let acceleration =
                            Vector3.TransformNormal(
                                MotionInput.vector (b.Velocity - before.Velocity) / (2.0f * config.TickSeconds),
                                Matrix4x4.CreateRotationY -yaw
                            )

                        let toBall = MotionInput.localPoint root yaw balls[tick]

                        // Ticks from the nearest touch of this foot, or blank away from the ball.
                        let task left =
                            let mutable touch = Unchecked.defaultof<BallTouch>

                            if (runtime :> IMotionPlanSource).TryTouch(actor, left, tick - 8, tick + 12, &touch) then
                                int touch.Family
                            else
                                -1

                        let (PlayerId id) = actor

                        let sole (leg: RigLimb) =
                            let ankle = scratch.World[leg.End]

                            let under =
                                leg.Socket - leg.SocketForward * Vector3.Dot(leg.Socket, leg.SocketForward)

                            struct (toWorld (Vector3.Transform(under, ankle)),
                                    toWorld (Vector3.Transform(leg.BallSocket, ankle)))

                        let struct (heelL, ballL) = sole rig.LeftLeg
                        let struct (heelR, ballR) = sole rig.RightLeg

                        String.Join(
                            ',',
                            [| ticks.ToString("0.###", CultureInfo.InvariantCulture)
                               string id
                               number (Vector2(velocity.X, velocity.Z).Length())
                               number (MathF.Atan2(local.X, local.Z))
                               number a.AngularVelocity
                               number acceleration.Z
                               number acceleration.X
                               clips[pose.Clip].Name
                               number pose.PlaybackRate
                               (if pose.Switched then "1" else "0")
                               number pose.LeftGround
                               number pose.RightGround
                               number (low rig.LeftLeg)
                               number (low rig.RightLeg)
                               number slide[0]
                               number slide[1]
                               (if plan.Body.Active then
                                    string (int plan.Body.Kind)
                                else
                                    "-1")
                               string (task true)
                               string (task false)
                               number worst
                               (if worstJoint < 0 then
                                    ""
                                else
                                    rig.Names[rig.JointNodes[worstJoint]])
                               number (MathF.Atan2(head.X, head.Z))
                               number (MathF.Asin(Math.Clamp(-head.Y, -1.0f, 1.0f)))
                               number (MathF.Atan2(chest.X, chest.Z))
                               number (MathF.Atan2(toBall.X, toBall.Z))
                               number (Vector2(toBall.X, toBall.Z).Length())
                               number (centre.Z / max 0.1f centre.Y)
                               number (centre.X / max 0.1f centre.Y)
                               number pose.Frame
                               number yaw
                               number heelL.X
                               number heelL.Y
                               number heelL.Z
                               number ballL.X
                               number ballL.Y
                               number ballL.Z
                               number heelR.X
                               number heelR.Y
                               number heelR.Z
                               number ballR.X
                               number ballR.Y
                               number ballR.Z
                               number root.X
                               number root.Z
                               number (scratch.World[rig.Pelvis].Translation.Y)
                               number (pitch chest)
                               number (clipWorld[rig.Pelvis].Translation.Y)
                               number (pitch (forwardIn clipWorld chestJoint)) |]
                        )
                        |> poses.WriteLine
                    | ValueNone -> ()
                | ValueNone -> ()
            | _ -> ()

        let mutable next = first

        let ingest (boundary: MotionBoundary) =
            runtime.Ingest boundary |> require
            let tick = int boundary.Tick
            previous[tick] <- boundary
            previous.Remove(tick - delay - 8) |> ignore
            balls.Remove(tick - delay - 8) |> ignore
            let spot = session.World.State.Ball.Position
            balls[tick] <- MotionInput.vector (Vector3(float32 spot.X, float32 spot.Y, float32 spot.Z))

            for e in boundary.Evidence do
                if float tick >= first && float tick < last then
                    let (PlayerId id) = e.Actor
                    let point = e.ConfirmedPoint |> ValueOption.defaultValue e.PredictedPoint

                    let speed (v: Vector3 voption) =
                        v |> ValueOption.map _.Length() |> ValueOption.defaultValue -1.0f |> number

                    let line: obj[] =
                        [| tick
                           id
                           e.Family
                           e.Effector
                           e.Phase
                           e.TaskId
                           int e.AvailableAt
                           int e.StartedAt
                           int e.CommitAt
                           int e.EndsAt
                           number point.X
                           number point.Y
                           number point.Z
                           number e.BallCenter.X
                           number e.BallCenter.Y
                           number e.BallCenter.Z
                           speed e.OutgoingVelocity
                           speed e.IncomingVelocity |]

                    tasks.WriteLine(String.Join(',', line))

            while next + 1.0 + float delay <= float tick do
                for root in previous[int next].Roots do
                    if root.Active then
                        sample root.Actor next

                next <- next + ticksPerFrame

        ingest (MatchSession.initialMotion session |> require)

        while session.World.State.Flow <> MatchFlow.MatchEnded
              && float (int session.World.State.Tick) < last + float delay do
            let advance =
                MatchSession.advanceTo (session.World.State.Tick + 1<subtick>) session
                |> require

            for boundary in advance.Motion do
                ingest boundary

            let state = session.World.State.Ball
            let tick = int session.World.State.Tick

            if float tick >= first then
                let shown = Replay.capture session.World

                let f (value: float) =
                    value.ToString("0.####", CultureInfo.InvariantCulture)

                let touch =
                    match state.LastTouch with
                    | Some(PlayerId id) -> id
                    | None -> 0

                let line: obj[] =
                    [| tick
                       f (float shown.BallX)
                       f (float shown.BallY)
                       f (float shown.BallZ)
                       f (float shown.BallVx)
                       f (float shown.BallVy)
                       f (float shown.BallVz)
                       f (float shown.BallSpinX)
                       f (float shown.BallSpinY)
                       f (float shown.BallSpinZ)
                       (state.Control.GetType().Name)
                       touch
                       session.World.State.Flow.GetType().Name |]

                ball.WriteLine(String.Join(',', line))

        0
