namespace FootballEngine.Client.Match3D

open System
open System.Numerics

type ViewerCamera =
    | Broadcast
    | Tactical
    | BehindGoal
    | Touchline
    | CloseUp

type ViewerCameraFrame =
    { Position: Vector3
      Target: Vector3
      FieldOfView: float32
      NearPlane: float32
      FarPlane: float32 }

/// A line along the near touchline that must not cross the picture, such as the main stand's roof edge: metres from
/// the halfway axis and metres up.
[<Struct>]
type SightObstacle = { Out: float32; Height: float32 }

module ViewerCamera =
    let all = [| Broadcast; Tactical; BehindGoal; Touchline; CloseUp |]

    let private radians degrees = MathF.PI * degrees / 180.0f

    let private broadcastLens = 30.0f
    /// The broadcast lens looks down this much at midfield and this much at the near touchline.
    let private farPitch, nearPitch = 31.0f, 45.0f
    let private broadcastYaw = 6.0f
    /// Steeper than this the picture turns into a map; a sliver of roof is the lesser evil.
    let private steepestPitch = 68.0f

    /// Room a lens needs below a roof's front edge: the sheet falls 1.5 m by the time it is over the lens, and the
    /// girders hang below the sheet.
    let private underRoof = 7.0f
    /// A roof that leaves less than this angle below it is passed over instead.
    let private shallowestUnder = 36.0f

    /// The pitch of a lens that follows play to the near touchline past the main stand's roof. Under a high roof it
    /// stays low enough to miss the girders; over a low one it rises until the bottom of the picture passes over
    /// every obstacle. The least change is continuous in the target, so the lens glides instead of jumping.
    let private pastRoof
        aspect
        (half: float32)
        (obstacles: SightObstacle list)
        (targetZ: float32)
        (distance: float32)
        (pitch: float32)
        =
        let clears (degrees: float32) (obstacle: SightObstacle) =
            let sine, cosine = MathF.Sin(radians degrees), MathF.Cos(radians degrees)
            let turn = radians broadcastYaw
            let out = targetZ + distance * cosine * MathF.Cos turn
            // The lens is turned a little, so one lower corner of the picture looks further back than the other.
            let inwards =
                (cosine - half * sine) * MathF.Cos turn - half * aspect * MathF.Sin turn

            let down = sine + half * cosine

            out <= obstacle.Out
            || (inwards > 0.0f
                && distance * sine - (out - obstacle.Out) * down / inwards >= obstacle.Height)

        let clear degrees =
            obstacles |> List.forall (clears degrees)

        let ceiling =
            match obstacles with
            | [] -> 90.0f
            | _ ->
                let lowest = obstacles |> List.map _.Height |> List.min

                MathF.Asin(Math.Clamp((lowest - underRoof) / distance, 0.0f, 1.0f)) * 180.0f
                / MathF.PI

        if ceiling >= shallowestUnder then
            min pitch ceiling
        elif clear pitch then
            pitch
        else
            let mutable low, high = pitch, steepestPitch

            for _ in 1..14 do
                let middle = (low + high) / 2.0f
                if clear middle then high <- middle else low <- middle

            high

    let frame mode aspect (obstacles: SightObstacle list) (focus: Vector3) =
        let aspect = max 0.1f aspect

        let position, target, fov =
            match mode with
            | Broadcast ->
                let distance = 48.0f
                // A narrow picture takes a wider lens: stepping back instead would put the camera behind the main
                // stand's roof.
                let half = MathF.Tan(radians (broadcastLens / 2.0f)) * max 1.0f (1.5f / aspect)
                // Rising rather than retreating keeps the camera out of the near-side stands.
                let edge = Math.Clamp((focus.Z - 16.0f) / 14.0f, 0.0f, 1.0f)
                let target = Vector3(focus.X, focus.Y, Math.Clamp(focus.Z - 2.5f, -14.0f, 22.0f))

                let pitch =
                    radians (
                        pastRoof aspect half obstacles target.Z distance (farPitch + edge * (nearPitch - farPitch))
                    )

                let yaw = radians broadcastYaw

                let forward =
                    Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch))

                target - forward * distance, target, 2.0f * MathF.Atan half
            | Tactical ->
                // A fixed full-pitch overview preserves team shape instead of chasing the carrier.
                let distance = 78.0f * max 1.0f (1.55f / aspect)
                Vector3(0.0f, distance, distance * 0.28f), Vector3.Zero, radians 60.0f
            | BehindGoal ->
                // Generated grounds put the end stand at least 8 m behind the goal line; the lens at x = 58 stays inside
                // that runoff, which keeps it out of every end stand and below every roof. The lens takes the end the
                // focus is at: from the far goal a corner or penalty is about 100 m away. A spot kick at 41.5 m aims
                // 5 m in front of the goal, so the goal line (69 degrees down), the spot (40) and the box edge (32)
                // all fit the 48 degree lens.
                let endSign = if focus.X < 0.0f then -1.0f else 1.0f
                let aim = Math.Clamp(MathF.Abs focus.X + 5.0f, 20.0f, 47.0f)

                Vector3(58.0f * endSign, 14.0f, 0.0f), Vector3(endSign * aim, 0.7f, focus.Z * 0.35f), radians 48.0f
            | Touchline ->
                // The near touchline runoff is at least 6.5 m deep, so z = 39 is always in front of the main stand.
                Vector3(focus.X * 0.65f, 9.0f, 39.0f),
                Vector3(focus.X, 0.9f, Math.Clamp(focus.Z, -22.0f, 14.0f)),
                radians 40.0f
            | CloseUp ->
                let target = Vector3(focus.X, 0.95f, focus.Z)
                target + Vector3(4.2f, 1.9f, 5.8f), target, radians 32.0f

        { Position = position
          Target = target
          FieldOfView = fov
          NearPlane = 0.1f
          FarPlane = 4000.0f }

    /// A free lens for judging assets up close in the real renderer: enlarging a broadcast capture shows its pixels,
    /// not the asset. Same clip planes as play, so depth precision is judged as it ships.
    let inspection (position: Vector3) (target: Vector3) (fovDegrees: float32) =
        { Position = position
          Target = target
          // A lens outside (0, 180) degrees has no perspective; the projection would throw on the render worker.
          FieldOfView = radians (Math.Clamp(fovDegrees, 1.0f, 179.0f))
          NearPlane = 0.1f
          FarPlane = 4000.0f }

    /// Straight down the world up axis has no horizon to keep level, so the far touchline becomes the top of the frame.
    let private upFor (frame: ViewerCameraFrame) =
        let forward = frame.Target - frame.Position
        let length = forward.Length()

        if length > 1e-6f && MathF.Abs(forward.Y / length) > 0.9999f then
            -Vector3.UnitZ
        else
            Vector3.UnitY

    let viewProjection aspect frame =
        Matrix4x4.CreateLookAt(frame.Position, frame.Target, upFor frame)
        * Matrix4x4.CreatePerspectiveFieldOfView(frame.FieldOfView, max 0.1f aspect, frame.NearPlane, frame.FarPlane)
        * Fenix.Engine.Core.Projection.reverseDepth
