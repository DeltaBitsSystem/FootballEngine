module FootballEngine.Client.Tests.GoalNetClothTests

open System
open System.IO
open System.Numerics
open Expecto
open FootballEngine.Client.Match3D

let private kitDirectory =
    Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "StadiumKit")

// Decoding the shipped kit takes about a second; every case builds its own net from the same immutable kit.
let private shipped =
    lazy
        (match StadiumKit.load kitDirectory with
         | Ok loaded -> loaded
         | Error error -> failtest error)

let private freshCloth () =
    match GoalNetBuilder.tryBuildFromKit (fst shipped.Value) with
    | Some cloth -> cloth
    | None -> failtest "the goal_net piece builds into a cloth simulation"

let private noPlayers: Vector3[] = [||]

// Inside the right goal's back net: a body at x = 53 m misses the cloth, at 54.3 m it pushes it.
let private defender = [| Vector3(54.3f, 0.0f, 0.0f) |]

let private backNetBulge (cloth: GoalNetCloth) =
    Array.init cloth.ParticleCount (fun i ->
        if not cloth.Pinned[i] && cloth.RestPositions[i].X > 52.5f then
            cloth.ParticlePositions[i].X - cloth.RestPositions[i].X
        else
            0.0f)
    |> Array.max

let private maxPinnedMove (cloth: GoalNetCloth) =
    Array.init cloth.ParticleCount (fun i ->
        if cloth.Pinned[i] then
            Vector3.Distance(cloth.ParticlePositions[i], cloth.RestPositions[i])
        else
            0.0f)
    |> Array.max

/// The ball crosses the right goal line at x = 52.5 and runs into the back net around x = 54.5 at 15.6 m/s.
/// Returns the peak back-net bulge over the run, since the net springs back once the ball has passed.
let private shot (cloth: GoalNetCloth) (startX: float32) (players: Vector3[]) =
    cloth.Reset()
    let mutable peak = 0.0f

    for step in 0..35 do
        let ball = Vector3(startX + float32 step * 0.25f, 1.4f, 0.0f)
        cloth.Step(0.016f, float32 (step + 1) * 0.016f, ball, 0.11f, players, players.Length)
        peak <- max peak (backNetBulge cloth)

    peak

let tests =
    testList
        "Goal net cloth"
        [ testCase "a ball passing through the goal mouth bulges the back net beyond what wind alone does" (fun _ ->
              let cloth = freshCloth ()
              let impact = shot cloth 49.0f noPlayers
              // Same wind timeline, ball kept far from both goals: only the wind moves the net.
              let control = shot cloth (-40.0f) noPlayers

              // The HEAD solver peaks at 0.114 m through the mouth against 0.037 m from wind alone.
              // Thresholds sit well inside that gap; a net the ball never touches would give 0.037 m and fail both.
              Expect.isGreaterThan impact 0.06f "the ball visibly bulges the back net outward"
              Expect.isGreaterThan (impact - control) 0.05f "the ball, not the wind, pushes the back net out")
          testCase "pinned frame vertices never move under the ball or a player standing in the net" (fun _ ->
              let cloth = freshCloth ()
              shot cloth 49.0f defender |> ignore

              Expect.isLessThan
                  (maxPinnedMove cloth)
                  1e-6f
                  "posts, crossbar and rails stay on their authored positions")
          testCase "the drawn back net hangs where the match engine stops the ball, at every height" (fun _ ->
              let cloth = freshCloth ()
              let engineBack = 52.5f + float32 FootballEngine.Core.Match.Pitch.GoalDepth

              // The slack middle of the roof hangs to about 2.29 m, so the back is read below it.
              let back =
                  cloth.RestPositions
                  |> Array.filter (fun p -> p.X > 52.5f + 1.0f && abs p.Z < 3.0f && p.Y > 0.1f && p.Y < 2.2f)
                  |> Array.groupBy (fun p -> int (MathF.Round(p.Y / 0.3f)))

              Expect.isGreaterThan back.Length 5 "rows from the hem to the roof"

              for _, row in back do
                  let deepest = row |> Array.map _.X |> Array.max
                  // A net sloping to the ground leaves the ball flying a metre beyond it on a high shot.
                  Expect.isGreaterThan deepest (engineBack - 0.05f) "no row hangs in front of the engine's net"
                  Expect.isLessThan deepest (engineBack + 0.25f) "nor out of the ball's reach")
          testCase "panels are sewn together: no two particles share a seam position" (fun _ ->
              let rest = (freshCloth ()).RestPositions
              let mutable nearest = Single.MaxValue

              for i in 0 .. rest.Length - 1 do
                  for j in i + 1 .. rest.Length - 1 do
                      nearest <- min nearest (Vector3.Distance(rest[i], rest[j]))

              Expect.isGreaterThan nearest 0.05f "an unwelded seam would open under wind or a shot")
          testCase "Reset returns every particle to the authored drape" (fun _ ->
              let cloth = freshCloth ()
              shot cloth 49.0f defender |> ignore
              cloth.Reset()

              Expect.equal cloth.ParticlePositions cloth.RestPositions "all particles back at rest"

              Expect.isTrue
                  (cloth.Vertices |> Array.forall (fun v -> Single.IsFinite v.Position.Y))
                  "vertices refreshed from the reset positions")
          testCase "a warm step with the ball and a player in play allocates nothing" (fun _ ->
              let cloth = freshCloth ()
              cloth.Reset()

              for step in 0..9 do
                  let ball = Vector3(50.0f + float32 step * 0.25f, 1.4f, 0.0f)
                  cloth.Step(0.016f, float32 step * 0.016f, ball, 0.11f, defender, defender.Length)

              let allocated () =
                  let before = GC.GetAllocatedBytesForCurrentThread()

                  for step in 10..69 do
                      let ball = Vector3(50.0f + float32 step * 0.25f, 1.4f, 0.0f)
                      cloth.Step(0.016f, float32 step * 0.016f, ball, 0.11f, defender, defender.Length)

                  GC.GetAllocatedBytesForCurrentThread() - before

              // A collection started by another test counts what was left of this thread's allocation block as used. That
              // reaches a round now and then; an allocation of the step itself is in all of them.
              let rounds = Array.init 5 (fun _ -> allocated ())
              Expect.equal (Array.min rounds) 0L "60 steps through the ball and body collision paths") ]
