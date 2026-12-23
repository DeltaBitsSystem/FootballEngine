namespace FootballEngine.Client.Animation

open FootballEngine

open System
open System.Numerics
open FootballEngine.Core.Match

/// What a plan carries from one of Core's boundaries to the next besides its tasks: the root, and where he looks.
module ActorPlanner =
    // Past this angle a target is behind him and either shoulder would do.
    let private behind = 2.4f

    let private gazeTarget config (before: float32) (root: MotionRootSample) =
        match root.AttentionTarget with
        | ValueNone -> Vector2.Zero
        | ValueSome target ->
            let eye =
                MotionInput.vector root.Position
                + Vector3.UnitY * (root.Morphology.Height * (1.65f / 1.8f))

            let local =
                MotionInput.localPoint eye (MotionInput.facing root.Facing) (MotionInput.vector target)

            let horizontal =
                max config.GazeNearDistance (MathF.Sqrt(local.X * local.X + local.Z * local.Z))

            // He keeps looking over the shoulder he began with, or a ball right behind him would swing his head across.
            let yaw =
                let angle = MathF.Atan2(local.X, local.Z)

                if abs angle > behind && angle * before < 0.0f then
                    -angle
                else
                    angle

            Vector2(
                Math.Clamp(yaw, -config.MaxGazeYaw, config.MaxGazeYaw),
                Math.Clamp(-MathF.Atan2(local.Y, horizontal), -config.MaxGazePitch, config.MaxGazePitch)
            )

    let initialize config tick (root: MotionRootSample) =
        let (PlayerId identity) = root.Actor
        let seed = uint64 (uint32 identity) * 0x9E3779B97F4A7C15UL + uint64 root.Generation

        { Root = root
          Tick = tick
          Hands = HandOverlay.empty
          Body = BodyOverlay.empty
          Gaze = gazeTarget config 0.0f root
          Seed = seed }

    let advance config tick (root: MotionRootSample) (previous: ActorPlan) =
        let desired = gazeTarget config previous.Gaze.X root
        let step = config.GazeRate * config.TickSeconds

        { previous with
            Root = root
            Tick = tick
            Gaze =
                Vector2(
                    previous.Gaze.X + Math.Clamp(desired.X - previous.Gaze.X, -step, step),
                    previous.Gaze.Y + Math.Clamp(desired.Y - previous.Gaze.Y, -step, step)
                ) }
