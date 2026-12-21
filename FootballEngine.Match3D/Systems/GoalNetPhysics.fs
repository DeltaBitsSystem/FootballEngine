namespace FootballEngine.Client.Match3D

open System
open System.Collections.Generic
open System.Numerics
open Fenix.Engine.Core
open Fenix.Gpu
open Silk.NET.WebGPU

/// Goal-net cloth for both stadium nets: wind, ball impact and player collision on Fenix's Verlet `Cloth`.
/// Stepping allocates nothing, so the net runs every frame and stays directly unit-testable.
[<Sealed>]
type GoalNetCloth
    (
        vertices: GpuVertex[],
        indices: uint32[],
        restPos: Vector3[],
        pinned: bool[],
        constraints: struct (int * int * float32)[],
        vertexToParticle: int[],
        goalBounds: (Vector3 * Vector3)[]
    ) =
    let particleCount = restPos.Length

    let clothConstraints =
        constraints
        |> Array.map (fun struct (a, b, restLength) ->
            { A = a
              B = b
              RestLength = restLength })

    let particleTriangles =
        let triangles = Array.zeroCreate<int> indices.Length

        for i = 0 to indices.Length - 1 do
            triangles[i] <- vertexToParticle[int indices[i]]

        triangles

    let normals = Array.zeroCreate<Vector3> particleCount

    let settings =
        { // Bleeds about 4.5% of velocity each step, so the net settles after a gust instead of ringing.
          Damping = 0.955f
          // Soft tether to the authored drape, so the net returns to shape between gusts instead of sagging away.
          RestStiffness = 14.0f
          // Well below 9.81 m/s^2: a light mesh that sags and drapes rather than falling like cloth.
          Gravity = Vector3(0.0f, -2.4f, 0.0f)
          // Three relaxation passes, the count the net was tuned with; each pass is a full sweep of the constraints.
          Iterations = 3
          // Removes most of a penetration per step, so a hit reads as a push rather than a snap.
          ContactResponse = 0.85f
          // Keeps the lowest free edge just above the turf, so the net never clips through the pitch.
          Floor = ValueSome 0.02f }

    let cloth = Cloth(restPos, pinned, clothConstraints, settings)

    // Multi-frequency breeze: two travelling waves under a slow gust envelope, so panels billow out of phase.
    let wind =
        ClothForce(fun cur time ->
            let phaseA = time * 1.9f + cur.Z * 0.85f + cur.Y * 0.55f
            let phaseB = time * 3.7f - cur.Z * 1.35f + cur.X * 0.25f
            let gust = 0.55f + 0.45f * MathF.Sin(time * 0.65f + cur.X * 0.08f)
            let wx = (MathF.Sin(phaseA) * 0.70f + MathF.Sin(phaseB) * 0.35f) * 1.15f * gust

            let wz =
                (MathF.Cos(phaseA * 0.8f) * 0.50f + MathF.Sin(phaseB * 1.1f) * 0.25f)
                * 0.75f
                * gust

            let wy = MathF.Sin(phaseA * 1.3f) * 0.20f * gust
            Vector3(wx, wy, wz))

    let mutable initialized = false
    let mutable lastBallPos = Vector3(0.0f, -100.0f, 0.0f)

    let insideExpandedBounds (minB: Vector3) (maxB: Vector3) (p: Vector3) (pad: float32) =
        p.X >= minB.X - pad
        && p.X <= maxB.X + pad
        && p.Y >= minB.Y - pad
        && p.Y <= maxB.Y + pad
        && p.Z >= minB.Z - pad
        && p.Z <= maxB.Z + pad

    let anyGoalNear (point: Vector3) (pad: float32) =
        let mutable near = false
        let mutable g = 0

        while not near && g < goalBounds.Length do
            let minB, maxB = goalBounds[g]
            near <- insideExpandedBounds minB maxB point pad
            g <- g + 1

        near

    let refreshVertices () =
        cloth.ComputeNormals(ReadOnlySpan<int>(particleTriangles), Span<Vector3>(normals))
        let positions = cloth.Positions

        for v = 0 to vertices.Length - 1 do
            let p = vertexToParticle[v]
            let src = vertices[v]

            vertices[v] <-
                { src with
                    Position = positions[p]
                    Normal = normals[p] }

    /// Current world-space vertex array ready to upload to WebGPU.
    member _.Vertices = vertices
    member _.Indices = indices
    member _.ParticleCount = particleCount
    member _.ConstraintCount = cloth.ConstraintCount
    member _.ParticlePositions = cloth.Positions
    member _.RestPositions = restPos
    member _.Pinned = pinned

    /// Resets both nets cleanly to their authored stadium drape (e.g., on replay seek or new match).
    member _.Reset() =
        cloth.Reset()
        initialized <- false
        refreshVertices ()

    /// Advances the cloth simulation by `dt` seconds under stadium wind, ball impact, and nearby player bodies.
    member _.Step
        (
            dt: float32,
            windTime: float32,
            ballPos: Vector3,
            ballRadius: float32,
            playerPositions: Vector3[],
            playerCount: int
        ) =
        if dt <= 0.0f then
            ()
        else
            let stepDt = Math.Clamp(dt, 0.004f, 0.033f)

            let ballVel =
                if initialized then
                    let raw = (ballPos - lastBallPos) / stepDt
                    let speed = raw.Length()
                    // Teleport jumps (replay seeks, kickoffs) would blast the net, so they are ignored.
                    if speed > 55.0f then Vector3.Zero else raw
                else
                    Vector3.Zero

            let prevBall =
                if initialized && ballVel.LengthSquared() > 0.0f then
                    lastBallPos
                else
                    ballPos

            lastBallPos <- ballPos
            initialized <- true

            cloth.Integrate(stepDt, windTime, wind)

            // Ball radius plus a shell, so the net is struck just before the ball's surface reaches it.
            let ballHitRadius = ballRadius + 0.18f

            if anyGoalNear ballPos 1.2f || anyGoalNear prevBall 1.2f then
                // Ball speed drags the net along at 0.022 per m/s, capped so one strike cannot fling the mesh.
                let impulseScale = Math.Clamp(ballVel.Length() * 0.022f, 0.0f, 0.42f)
                cloth.CollideSweptSphere(prevBall, ballPos, ballHitRadius, ballVel * (stepDt * impulseScale))

            // Bodies below -10 m are not on the pitch, so they cannot touch the net.
            for idx = 0 to (min playerCount playerPositions.Length) - 1 do
                let body = playerPositions[idx]

                if body.Y > -10.0f && anyGoalNear body 0.8f then
                    // Column from knee to head height: the upper body and a diving keeper press the net, not the feet.
                    cloth.CollideUprightCylinder(body, 0.36f, 0.05f, 1.80f)

            cloth.Solve()
            refreshVertices ()

module GoalNetBuilder =
    // Matches kit_pieces.py goal dimensions (7.32 x 2.44 m inside, roof y = -0.90, base y = -2.00).
    let private halfW = 3.66f
    let private goalH = 2.44f
    let private roofY = -0.90f
    let private baseY = -2.00f
    let private railZ = 0.035f

    /// Converts a StadiumKit glTF Y-up vertex into world Y-up space, matching StadiumScene.wgsl kitVertex.
    let private kitToWorld (placeX: float32) (yawDeg: float32) (v: Vector3) =
        let bx, by, bz = v.X, -v.Z, v.Y
        let rad = yawDeg * MathF.PI / 180.0f
        let c, s = MathF.Cos rad, MathF.Sin rad
        let rx = c * bx - s * by + placeX
        let ry = s * bx + c * by
        let rz = bz
        Vector3(rx, rz, -ry)

    let private kitNormalToWorld (yawDeg: float32) (n: Vector3) =
        let bx, by, bz = n.X, -n.Z, n.Y
        let rad = yawDeg * MathF.PI / 180.0f
        let c, s = MathF.Cos rad, MathF.Sin rad
        let rx = c * bx - s * by
        let ry = s * bx + c * by
        Vector3.Normalize(Vector3(rx, bz, -ry))

    /// Pins particles attached to the posts, crossbar, roof bars, rear stanchions, and ground rail.
    let private isPinnedLocal (gltfPos: Vector3) : bool =
        // Blender local goal space: bx = width (-3.66..3.66), by = depth (0..-2.0), bz = height (0..2.44).
        let bx, by, bz = gltfPos.X, -gltfPos.Z, gltfPos.Y
        let onPost = abs bx >= halfW - 0.08f && by >= -0.14f
        let onCrossbar = bz >= goalH - 0.08f && by >= -0.14f
        let onRearRoof = bz >= goalH - 0.08f && abs (by - roofY) <= 0.09f
        let onSideRoof = abs bx >= halfW - 0.08f && bz >= goalH - 0.08f
        let onGroundRail = bz <= railZ + 0.06f

        let onStanchion =
            if abs bx >= halfW - 0.08f then
                let t = Math.Clamp((bz - railZ) / (goalH - railZ), 0.0f, 1.0f)
                let expectedY = baseY + (roofY - baseY) * t
                abs (by - expectedY) <= 0.14f
            else
                false

        onPost || onCrossbar || onRearRoof || onSideRoof || onGroundRail || onStanchion

    /// Builds a combined two-goal cloth mesh from the authored StadiumKit `goal_net` piece.
    let tryBuildFromKit (kit: StadiumKitData) : GoalNetCloth option =
        match StadiumKit.pieceIndex kit "goal_net" with
        | None -> None
        | Some pieceIdx ->
            let piece = kit.Pieces[pieceIdx]
            // LOD1 (~736 tris/goal, 30 cm grid) is the sweet spot: crisp 120 mm net texture + < 0.1 ms cloth physics.
            let lod =
                if piece.Lods.Length > 1 then
                    piece.Lods[1]
                else
                    piece.Lods[0]

            let range = if lod.Blended.Count > 0u then lod.Blended else lod.Opaque

            if range.Count = 0u then
                None
            else
                let outVertices = ResizeArray<GpuVertex>()
                let outIndices = ResizeArray<uint32>()
                let restPositions = ResizeArray<Vector3>()
                let pinnedFlags = ResizeArray<bool>()
                let vertexToParticle = ResizeArray<int>()
                let constraintSet = HashSet<int64>()
                let constraints = ResizeArray<struct (int * int * float32)>()
                let goalBounds = ResizeArray<Vector3 * Vector3>()

                let addEdge (a: int) (b: int) =
                    if a <> b then
                        let lo, hi = if a < b then a, b else b, a
                        let key = (int64 lo <<< 32) ||| int64 hi

                        if constraintSet.Add key then
                            let len = Vector3.Distance(restPositions[lo], restPositions[hi])

                            if len > 1e-4f then
                                constraints.Add(struct (lo, hi, len))

                let placements = [| -52.5f, -90.0f; 52.5f, 90.0f |]

                for (placeX, yawDeg) in placements do
                    // Weld coincident vertices within this goal so roof, back, and side panels share edges cleanly.
                    let weldMap = Dictionary<struct (int * int * int), int>()
                    let srcToOutVertex = Dictionary<uint32, uint32>()
                    let mutable minB = Vector3(Single.MaxValue)
                    let mutable maxB = Vector3(Single.MinValue)

                    let firstIdx = int range.First
                    let countIdx = int range.Count

                    for i = 0 to countIdx - 1 do
                        let srcIndex = kit.Indices[firstIdx + i]

                        let outIdx =
                            match srcToOutVertex.TryGetValue srcIndex with
                            | true, existing -> existing
                            | false, _ ->
                                let srcVert = kit.Vertices[int srcIndex]
                                let worldPos = kitToWorld placeX yawDeg srcVert.Position
                                let worldNormal = kitNormalToWorld yawDeg srcVert.Normal
                                minB <- Vector3.Min(minB, worldPos)
                                maxB <- Vector3.Max(maxB, worldPos)

                                let qKey =
                                    struct (int (MathF.Round(worldPos.X * 100.0f)),
                                            int (MathF.Round(worldPos.Y * 100.0f)),
                                            int (MathF.Round(worldPos.Z * 100.0f)))

                                let pIdx =
                                    match weldMap.TryGetValue qKey with
                                    | true, existingP ->
                                        if isPinnedLocal srcVert.Position then
                                            pinnedFlags[existingP] <- true

                                        existingP
                                    | false, _ ->
                                        let created = restPositions.Count
                                        restPositions.Add worldPos
                                        pinnedFlags.Add(isPinnedLocal srcVert.Position)
                                        weldMap[qKey] <- created
                                        created

                                let nextVertIdx = uint32 outVertices.Count

                                outVertices.Add
                                    { srcVert with
                                        Position = worldPos
                                        Normal = worldNormal
                                        RootIndex = uint32 SceneRoot.stadium }

                                vertexToParticle.Add pIdx
                                srcToOutVertex[srcIndex] <- nextVertIdx
                                nextVertIdx

                        outIndices.Add outIdx

                    // Connect every triangle edge in this goal into cloth distance constraints.
                    let baseOut = outIndices.Count - countIdx
                    let mutable t = 0

                    while t + 2 < countIdx do
                        let p0 = vertexToParticle[int outIndices[baseOut + t]]
                        let p1 = vertexToParticle[int outIndices[baseOut + t + 1]]
                        let p2 = vertexToParticle[int outIndices[baseOut + t + 2]]
                        addEdge p0 p1
                        addEdge p1 p2
                        addEdge p2 p0
                        t <- t + 3

                    goalBounds.Add(minB, maxB)

                Some(
                    GoalNetCloth(
                        outVertices.ToArray(),
                        outIndices.ToArray(),
                        restPositions.ToArray(),
                        pinnedFlags.ToArray(),
                        constraints.ToArray(),
                        vertexToParticle.ToArray(),
                        goalBounds.ToArray()
                    )
                )

/// Live WebGPU viewer system that steps `GoalNetCloth` and uploads deformed net vertices each frame.
[<Sealed>]
type GoalNetSystem private (cloth: GoalNetCloth, mesh: GpuMesh) =
    let playerScratch = Array.zeroCreate<Vector3> SceneRoot.playerCount
    let mutable lastTime = nan
    let mutable disposed = false

    let draws =
        [ { Mesh = mesh
            FirstIndex = 0u
            IndexCount = mesh.IndexCount
            FirstInstance = 0u
            InstanceCount = 1u
            Shadow = NoShadow
            Layer = BlendedLayer } ]

    static member Create(gpu: GpuDevice, kit: StadiumKitData) : Result<GoalNetSystem option, GpuError> =
        match GoalNetBuilder.tryBuildFromKit kit with
        | None -> Ok None
        | Some cloth ->
            ViewerSystems.uploadMesh gpu ("goal-net-cloth", cloth.Vertices, cloth.Indices)
            |> Result.map (Option.map (fun mesh -> new GoalNetSystem(cloth, mesh)))

    interface IViewerSystem with
        member _.Update(scene: FootballEngine.Client.Match3D.SceneFrame) =
            let now = scene.TimeSeconds

            let dt =
                if Double.IsNaN lastTime then
                    0.016f
                else
                    let raw = float32 (now - lastTime)
                    // Handle 1-hour wrap or seek jumps gracefully without exploding the cloth.
                    if raw < -0.5f || raw > 0.5f then
                        cloth.Reset()
                        0.016f
                    else
                        raw

            lastTime <- now

            if dt > 0.0001f then
                let ballPos = scene.RootTransforms[SceneRoot.ball].Translation

                for i = 0 to SceneRoot.playerCount - 1 do
                    playerScratch[i] <- scene.RootTransforms[i].Translation

                cloth.Step(dt, float32 now, ballPos, MatchBallMesh.radius, playerScratch, SceneRoot.playerCount)
                mesh.Vertices.Write(ReadOnlySpan cloth.Vertices)

        member _.Collect target =
            for draw in draws do
                target.Add draw

    interface IDisposable with
        member _.Dispose() =
            if not disposed then
                disposed <- true
                (mesh.Vertices :> IDisposable).Dispose()
                (mesh.Indices :> IDisposable).Dispose()
