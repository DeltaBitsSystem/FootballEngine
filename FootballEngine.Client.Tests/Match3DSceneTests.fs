module FootballEngine.Client.Tests.Match3DSceneTests

open System
open System.Numerics
open Expecto
open Fenix.Gpu
open FootballEngine
open FootballEngine.LiveMatch
open FootballEngine.Client.Match3D
open FootballEngine.Client.Views.Components

let private jointCount = 2
let private aspect = 16.0f / 9.0f

let private player (id: int) (x: float) (y: float) (slot: int) (isHome: bool) (hasBall: bool) : RenderPlayer =
    { Id = (PlayerId id)
      Position = { X = x; Y = y }
      Height = 0.0
      VelocityZ = 0.0
      Velocity = { X = 0.0; Y = 0.0 }
      Acceleration = { X = 0.0; Y = 0.0 }
      BodyFacing = 0.0
      AngularVelocity = 0.0
      TravelDistance = 0.0
      State = Idle
      VisualSlot = slot
      ShortName = $"P{id}"
      Condition = 90
      IsHome = isHome
      HasBall = hasBall
      IsSidelined = false
      RestartRole = RestartRoleVisual.NoRestartRole }

let private ballAt (x: float) (y: float) : RenderBall =
    { Position = { X = x; Y = y }
      Velocity = { X = 0.0; Y = 0.0 }
      VelocityZ = 0.0
      Orientation = Quaternion.Identity
      AngularVelocity = Vector3.Zero
      Radius = 0.11
      FootMotion = None
      Held = false
      Height = 0.0 }

let private renderFrame (players: RenderPlayer array) (ball: RenderBall) : RenderFrame =
    { Players = players
      Ball = ball
      Officials = [||]
      TimeSeconds = 1.1
      HomeScore = 0
      AwayScore = 0
      AttackingClubId = None
      Momentum = 0.0
      Situation = MatchSituation.Live
      Goal = ValueNone
      Restart = ValueNone
      HomeName = "Home FC"
      AwayName = "Away FC"
      CompetitionName = None }

let private sun: SunState =
    { Direction = Vector3.Normalize(Vector3(0.3f, 0.8f, 0.5f))
      Radiance = Vector3(1.0f, 0.9f, 0.8f)
      EnvironmentIntensity = 0.5f
      Night = 1.0f
      Cloud = 0.25f
      Wet = 0.75f
      Rain = 0.6f }

let private sceneInput (mode: ViewerCamera) (frame: RenderFrame) : SceneInput =
    { CameraMode = mode
      Inspection = None
      SightObstacles = []
      Aspect = aspect
      PictureWidth = 1920
      PictureHeight = 1080
      Jitter = System.Numerics.Vector2.Zero
      TimeSeconds = 12.5
      Frame = frame
      JointPalettes =
        Array.init (SceneRoot.paletteSlots * jointCount) (fun index ->
            Matrix4x4.CreateTranslation(float32 index, 0.0f, 0.0f))
      JointCount = jointCount
      Places =
        let places = Array.create SceneRoot.paletteSlots Vector3.Zero

        for player in frame.Players do
            places[(if player.IsHome then 0 else SceneRoot.awayFirst) + player.VisualSlot] <-
                Vector3(float32 player.Position.X, float32 player.Height, -float32 player.Position.Y)

        places
      Ball = KeptBall.Centre frame.Ball
      Soles = Array.empty
      Hair = Array.create HairSwing.count Vector4.Zero
      BallMeshRadius = 0.11f
      BoardPerimeter = Vector4.Zero
      BoardFascia = Vector4.Zero
      Sun = sun
      LightViewProjection = Matrix4x4.CreateScale(2.0f) }

let private carrierPlayers =
    [| player 1 3.0 4.0 0 true true; player 12 -7.0 2.0 10 false false |]

let private looseBallPlayers =
    [| player 1 3.0 4.0 0 true false; player 12 -7.0 2.0 10 false false |]

let private standardBall = ballAt 1.5 -2.5

let private expectBuilt (input: SceneInput) : SceneFrame =
    match SceneBuilder.build input with
    | Ok scene -> scene
    | Error error -> failtestf "the scene builder rejected a valid frame: %A" error

let private translationOf (matrix: Matrix4x4) =
    Vector3(matrix.M41, matrix.M42, matrix.M43)

let tests =
    testList
        "Match3D scene"
        [ testCase "the camera WGSL struct is generated from the layout the packer writes" (fun _ ->
              let wgsl = CameraUniform.wgsl
              Expect.stringContains wgsl "struct Camera {" "the struct"

              Expect.stringContains
                  wgsl
                  $"rootTransforms: array<mat4x4<f32>, {SceneRoot.count}>"
                  "one root transform per scene root"

              Expect.isLessThan (wgsl.IndexOf "position:") (wgsl.IndexOf "sunAndEnvironment:") "member order")
          testCase "an athlete is drawn as finely as his size in the picture asks for" (fun _ ->
              let errors = [| 0.0f; 0.0015f; 0.004f; 0.010f; 0.025f |]

              let camera height : CameraState =
                  let position = Vector3(0.0f, 2.0f, 0.0f)

                  let vp =
                      Matrix4x4.CreateLookAt(position, Vector3(0.0f, 2.0f, -10.0f), Vector3.UnitY)
                      * Matrix4x4.CreatePerspectiveFieldOfView(0.5f, 1.7f, 0.1f, 400.0f)

                  { ViewProjection = vp
                    JitteredViewProjection = vp
                    Inverse = Matrix4x4.Identity
                    Position = position
                    Forward = -Vector3.UnitZ
                    NearPlane = 0.1f
                    FarPlane = 400.0f
                    FieldOfView = 0.5f
                    Aspect = 1.7f
                    PictureHeight = height }

              let at height x z =
                  let camera = camera height
                  let frustum = Fenix.Engine.Core.Frustum.fromViewProjection camera.ViewProjection
                  AthleteDetail.choose errors camera frustum (Matrix4x4.CreateTranslation(x, 0.0f, z))

              Expect.equal (at 1440 0.0f -3.0f) 0 "a close-up shows the authored mesh"
              let levels = [ -3.0f; -12.0f; -30.0f; -80.0f; -300.0f ] |> List.map (at 1440 0.0f)
              Expect.equal levels (List.sort levels) "he never gets finer by walking away"
              Expect.equal (List.last levels) 4 "far away the coarsest is enough"
              Expect.isGreaterThan (at 720 0.0f -30.0f) (at 2880 0.0f -30.0f) "a larger picture asks for more"
              Expect.equal (at 1440 0.0f 20.0f) AthleteDetail.unseen "behind the lens he only casts a shadow"

              Expect.equal
                  (AthleteDetail.choose
                      errors
                      (camera 1440)
                      (Fenix.Engine.Core.Frustum.fromViewProjection (camera 1440).ViewProjection)
                      (Matrix4x4.CreateTranslation(0.0f, -100000.0f, 0.0f)))
                  AthleteDetail.absent
                  "an empty place in the squad is not drawn at all")
          testCase "uniform element indices equal the hand-derived WGSL byte offsets divided by four" (fun _ ->
              // Worked out by hand from the Camera struct: a 64-byte matrix, then 28 matrices (1792 bytes), then vectors.
              Expect.equal CameraUniform.viewProjection 0 "viewProjection at byte 0"
              Expect.equal CameraUniform.rootTransforms 16 "rootTransforms at byte 64"
              Expect.equal CameraUniform.position 464 "position at byte 1856"
              Expect.equal CameraUniform.sunAndEnvironment 468 "sunAndEnvironment at byte 1872"
              Expect.equal CameraUniform.sunRadiance 472 "sunRadiance at byte 1888"
              Expect.equal CameraUniform.weather 476 "weather at byte 1904"
              Expect.equal CameraUniform.lightViewProjection 480 "lightViewProjection at byte 1920"
              Expect.equal CameraUniform.movingLightViewProjection 496 "movingLightViewProjection at byte 1984"
              Expect.equal CameraUniform.inverseViewProjection 512 "inverseViewProjection at byte 2048"
              Expect.equal CameraUniform.boardPerimeter 528 "boardPerimeter at byte 2112"
              Expect.equal CameraUniform.boardFascia 532 "boardFascia at byte 2128"
              Expect.equal CameraUniform.contacts 536 "contacts at byte 2144"
              Expect.equal CameraUniform.hair 936 "four boot points for each of 25 actors end at byte 3744"
              Expect.equal CameraUniform.unjitteredViewProjection 1036 "unjitteredViewProjection at byte 4144"
              Expect.equal CameraUniform.prevViewProjection 1052 "prevViewProjection at byte 4208"
              Expect.equal CameraUniform.prevRootTransforms 1068 "prevRootTransforms at byte 4272"
              Expect.equal CameraUniform.elementCount 1516 "28 previous root matrices end at byte 6064")

          testCase "packCamera writes every named field at its layout offset" (fun _ ->
              let unjittered =
                  Matrix4x4(
                      1.0f,
                      2.0f,
                      3.0f,
                      4.0f,
                      5.0f,
                      6.0f,
                      7.0f,
                      8.0f,
                      9.0f,
                      10.0f,
                      11.0f,
                      12.0f,
                      13.0f,
                      14.0f,
                      15.0f,
                      16.0f
                  )

              let jittered = Matrix4x4.CreateScale(4.0f)

              let camera: CameraState =
                  { ViewProjection = unjittered
                    JitteredViewProjection = jittered
                    Inverse = Matrix4x4.CreateScale(0.5f)
                    Position = Vector3(1.0f, 2.0f, 3.0f)
                    Forward = -Vector3.UnitZ
                    NearPlane = 0.1f
                    FarPlane = 4000.0f
                    FieldOfView = 0.5f
                    Aspect = aspect
                    PictureHeight = 1080 }

              let scene: SceneFrame =
                  { Camera = camera
                    Sun = sun
                    LightViewProjection = Matrix4x4.CreateScale(2.0f)
                    MovingLightViewProjection = Matrix4x4.CreateScale(3.0f)
                    TimeSeconds = 12.5
                    RootTransforms =
                      Array.init SceneRoot.count (fun root -> Matrix4x4.CreateTranslation(float32 root, 0.0f, 0.0f))
                    JointPalettes = [||]
                    Contacts = Array.init GroundContact.count (fun index -> Vector4(float32 index, 0.0f, 0.0f, 0.0f))
                    Hair = Array.init HairSwing.count (fun index -> Vector4(0.0f, float32 index, 0.0f, 0.0f))
                    ShowGrassDetail = false
                    BoardPerimeter = Vector4(1.0f, 2.0f, 0.75f, 0.0f)
                    BoardFascia = Vector4(3.0f, 4.0f, 0.5f, 0.0f) }

              let prevVp = Matrix4x4.CreateScale(5.0f)

              let prevRoots =
                  Array.init SceneRoot.count (fun root -> Matrix4x4.CreateTranslation(0.0f, float32 root, 0.0f))

              let data = Array.zeroCreate<float32> CameraUniform.elementCount
              CameraUniform.packCamera data scene prevVp prevRoots
              Expect.equal data[CameraUniform.viewProjection] 4.0f "viewProjection carries jittered projection"
              Expect.equal data[CameraUniform.unjitteredViewProjection + 1] 2.0f "row-major M12 after M11"
              Expect.equal data[CameraUniform.prevViewProjection] 5.0f "prevViewProjection M11"
              Expect.equal data[CameraUniform.rootTransforms + 22 * 16 + 12] 22.0f "ball root translation X"
              Expect.equal data[CameraUniform.prevRootTransforms + 22 * 16 + 13] 22.0f "previous ball root Y"
              Expect.equal data[CameraUniform.position] 1.0f "camera position X"
              Expect.equal data[CameraUniform.position + 3] 12.5f "wind clock sits in the w of position"
              Expect.equal data[CameraUniform.sunAndEnvironment + 3] 0.5f "environment intensity sits in w"
              Expect.equal data[CameraUniform.sunRadiance + 3] 0.0f "sunRadiance w is kept zero"
              Expect.equal data[CameraUniform.weather] 1.0f "night"
              Expect.equal data[CameraUniform.weather + 1] 0.25f "cloud"
              Expect.equal data[CameraUniform.weather + 2] 0.75f "wet"
              Expect.equal data[CameraUniform.weather + 3] 0.6f "rain"
              Expect.equal data[CameraUniform.lightViewProjection] 2.0f "light matrix M11"
              Expect.equal data[CameraUniform.movingLightViewProjection] 3.0f "moving casters' light matrix M11"
              Expect.equal data[CameraUniform.contacts + 99 * 4] 99.0f "the last boot"
              Expect.equal data[CameraUniform.hair + 24 * 4 + 1] 24.0f "the last official's hair"
              Expect.equal data[CameraUniform.inverseViewProjection + 5] 0.5f "inverse matrix M22"
              Expect.equal data[CameraUniform.boardPerimeter + 2] 0.75f "perimeter slide progress"
              Expect.equal data[CameraUniform.boardFascia + 2] 0.5f "fascia slide progress")

          testCase "sub-pixel jitter shifts JitteredViewProjection while leaving ViewProjection unjittered" (fun _ ->
              let baseInput =
                  sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall)

              let unjittered = expectBuilt baseInput

              let jittered =
                  expectBuilt
                      { baseInput with
                          Jitter = System.Numerics.Vector2(0.25f, -0.25f) }

              Expect.equal
                  jittered.Camera.ViewProjection
                  unjittered.Camera.ViewProjection
                  "ViewProjection stays unjittered"

              Expect.notEqual
                  jittered.Camera.JitteredViewProjection
                  unjittered.Camera.ViewProjection
                  "jittered projection shifts"

              Expect.equal
                  unjittered.Camera.JitteredViewProjection
                  unjittered.Camera.ViewProjection
                  "zero jitter is identity")

          testCase "boots follow the pose and the player, and an empty slot leaves no mark" (fun _ ->
              let sole joint x =
                  { Joint = joint
                    Rest = Vector3(x, 0.0f, 0.0f) }

              let scene =
                  { sceneInput ViewerCamera.Broadcast (renderFrame looseBallPlayers standardBall) with
                      JointPalettes =
                          Array.init (SceneRoot.paletteSlots * jointCount) (fun index ->
                              Matrix4x4.CreateTranslation(0.0f, 0.1f * float32 (index % jointCount), 0.0f))
                      Soles = [| sole 0 0.0f; sole 0 0.2f; sole 1 0.0f; sole 1 0.2f |] }
                  |> expectBuilt

              let boot index =
                  let contact = scene.Contacts[index]
                  Vector3(contact.X, contact.Y, contact.Z)

              let root = translationOf scene.RootTransforms[0]
              Expect.isLessThan (Vector3.Distance(boot 0, root)) 1e-4f "the planted heel is where the player stands"
              Expect.floatClose Accuracy.medium (float (Vector3.Distance(boot 0, boot 1))) 0.2 "the toe is ahead of it"
              Expect.floatClose Accuracy.medium (float (boot 2).Y) 0.1 "the raised foot is off the grass"
              Expect.isLessThan (boot GroundContact.pointsPerActor).Y -1.0f "nobody stands in the next slot"

              let shader = ViewerShaders.source "PitchSurface" |> Option.get
              Expect.stringContains shader $"const ACTORS = {SceneRoot.paletteSlots}u;" "the shader walks every slot"
              Expect.stringContains shader $"const BALL_ROOT = {SceneRoot.ball}u;" "and finds the ball")
          testCase "builder places 22 player roots, the ball, the stadium and the carrier marker" (fun _ ->
              let scene =
                  expectBuilt (sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall))

              Expect.equal scene.RootTransforms.Length SceneRoot.count "one transform per root"

              Expect.equal
                  (translationOf scene.RootTransforms[0])
                  (Vector3(3.0f, 0.0f, -4.0f))
                  "home slot 0 at pitch (3, 4)"

              Expect.equal
                  (translationOf scene.RootTransforms[21])
                  (Vector3(-7.0f, 0.0f, -2.0f))
                  "away slot 10 is root 21"

              let hidden =
                  [ 1..10 ]
                  @ [ 12..20 ]
                  @ [ SceneRoot.officialFirst .. SceneRoot.officialFirst + SceneRoot.officialCount - 1 ]

              for root in hidden do
                  Expect.isLessThan
                      (scene.RootTransforms[root].M42)
                      (-99999.0f)
                      $"unused root {root} is parked below the pitch"

              Expect.equal
                  (translationOf scene.RootTransforms[SceneRoot.ball])
                  (Vector3(1.5f, 0.11f, 2.5f))
                  "ball root"

              Expect.equal scene.RootTransforms[SceneRoot.stadium] Matrix4x4.Identity "stadium root is identity"

              Expect.equal
                  (translationOf scene.RootTransforms[SceneRoot.carrierMarker])
                  (Vector3(3.0f, 0.0f, -4.0f))
                  "the marker follows the carrier")

          testCase "the referee and both assistants stand at their own roots, facing as the frame says" (fun _ ->
              let official x y facing assistant : RenderOfficial =
                  { Position = { X = x; Y = y }
                    Facing = facing
                    Signal = OfficialSignal.NoSignal
                    Points = 0.0
                    IsAssistant = assistant }

              let frame =
                  { renderFrame carrierPlayers standardBall with
                      Officials =
                          [| official 5.0 6.0 0.0 false
                             official 20.0 -34.0 (Math.PI / 2.0) true
                             official -15.0 34.0 Math.PI true |] }

              let scene = expectBuilt (sceneInput ViewerCamera.Broadcast frame)

              let expected =
                  [ Vector3(5.0f, 0.0f, -6.0f)
                    Vector3(20.0f, 0.0f, 34.0f)
                    Vector3(-15.0f, 0.0f, -34.0f) ]

              for index, position in List.indexed expected do
                  let root = scene.RootTransforms[SceneRoot.officialFirst + index]
                  Expect.isLessThan (Vector3.Distance(translationOf root, position)) 1e-4f $"official {index} root"

              // Pitch facing 0 looks down +X; the yaw puts the model's forward (+Z) there, as for a player.
              let forward =
                  Vector3.TransformNormal(Vector3.UnitZ, scene.RootTransforms[SceneRoot.officialFirst])

              Expect.isGreaterThan forward.X 0.999f "the referee faces +X when his facing is 0"

              for root in [ SceneRoot.ball; SceneRoot.stadium; SceneRoot.carrierMarker ] do
                  Expect.isFalse
                      ([ SceneRoot.officialFirst .. SceneRoot.officialFirst + SceneRoot.officialCount - 1 ]
                       |> List.contains root)
                      $"root {root} keeps its fixed contract")

          testCase "a carrier drives the camera focus and a loose ball drives it otherwise" (fun _ ->
              let carried =
                  expectBuilt (sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall))

              let carriedFrame =
                  ViewerCamera.frame ViewerCamera.Broadcast aspect [] (Vector3(3.0f, 1.0f, -4.0f))

              Expect.equal carried.Camera.Position carriedFrame.Position "focus is the carrier's pitch position"

              let loose =
                  expectBuilt (sceneInput ViewerCamera.Broadcast (renderFrame looseBallPlayers standardBall))

              let looseFrame =
                  ViewerCamera.frame ViewerCamera.Broadcast aspect [] (Vector3(1.5f, 1.0f, 2.5f))

              Expect.equal loose.Camera.Position looseFrame.Position "focus is the ball's ground position"
              Expect.isFalse (loose.Camera.Position = carried.Camera.Position) "the two focus rules must differ")

          testCase "grass detail switches exactly at the 12 m camera height" (fun _ ->
              Expect.isTrue (SceneBuilder.grassDetailVisible 11.9f) "11.9 m is inside the detail band"
              Expect.isFalse (SceneBuilder.grassDetailVisible 12.1f) "12.1 m is outside the detail band"

              let frame = renderFrame carrierPlayers standardBall
              let closeUp = expectBuilt (sceneInput ViewerCamera.CloseUp frame)
              Expect.isLessThan closeUp.Camera.Position.Y 12.0f "the close-up camera sits near 2.9 m"
              Expect.isTrue closeUp.ShowGrassDetail "a low camera shows the grass detail"

              let broadcast = expectBuilt (sceneInput ViewerCamera.Broadcast frame)
              Expect.isGreaterThan broadcast.Camera.Position.Y 12.0f "the broadcast camera sits above the band"
              Expect.isFalse broadcast.ShowGrassDetail "a broadcast camera hides the subpixel blades")

          testCase "the same input produces the same frame regardless of earlier calls" (fun _ ->
              let input =
                  sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall)

              let first = expectBuilt input

              expectBuilt (sceneInput ViewerCamera.CloseUp (renderFrame looseBallPlayers standardBall))
              |> ignore

              let second = expectBuilt input

              let pack scene =
                  let data = Array.zeroCreate<float32> CameraUniform.elementCount
                  CameraUniform.packCamera data scene scene.Camera.ViewProjection scene.RootTransforms
                  data

              Expect.equal (pack first) (pack second) "packed uniform is stable"

              // The renderer reuses one scratch buffer: a pack over stale values must leave nothing of them behind.
              let reused = Array.create CameraUniform.elementCount nanf
              CameraUniform.packCamera reused first first.Camera.ViewProjection first.RootTransforms
              Expect.equal reused (pack first) "packing into a reused buffer overwrites every element"

              Expect.equal first.RootTransforms second.RootTransforms "root transforms are stable"

              Expect.isTrue
                  (obj.ReferenceEquals(first.JointPalettes, input.JointPalettes))
                  "palettes are borrowed, so a frame makes no per-frame copy")

          testCase "rejected frames name the broken invariant" (fun _ ->
              let rejected (input: SceneInput) =
                  match SceneBuilder.build input with
                  | Error error -> error
                  | Ok _ -> failtest "an invalid frame was accepted"

              let twoCarriers = [| player 1 3.0 4.0 0 true true; player 2 -1.0 0.0 1 true true |]

              Expect.equal
                  (rejected (sceneInput ViewerCamera.Broadcast (renderFrame twoCarriers standardBall)))
                  (InvalidFrame "a render frame cannot have multiple ball carriers")
                  "a second carrier is refused"

              Expect.equal
                  (rejected (
                      sceneInput ViewerCamera.Broadcast (renderFrame [| player 1 0.0 0.0 11 true false |] standardBall)
                  ))
                  (InvalidFrame "player 1 has invalid visual slot 11")
                  "slot 11 is outside a team"

              Expect.equal
                  (rejected (
                      sceneInput
                          ViewerCamera.Broadcast
                          (renderFrame [| player 1 0.0 0.0 0 true false; player 2 1.0 1.0 0 true false |] standardBall)
                  ))
                  (InvalidFrame "multiple players occupy visual slot 0 for the same team")
                  "two players cannot share a seat"

              let standard =
                  sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall)

              let shortPalettes = { standard with JointPalettes = [||] }

              match rejected shortPalettes with
              | InvalidPalettes _ -> ()
              | other -> failtestf "expected a palette rejection, got %A" other)

          testCase "a non-finite pose or ball is rejected instead of reaching the GPU as NaN" (fun _ ->
              let rejected (input: SceneInput) =
                  match SceneBuilder.build input with
                  | Error error -> error
                  | Ok _ -> failtest "a NaN frame was accepted"

              let nanPlayer =
                  { player 1 3.0 4.0 0 true true with
                      Position = { X = nan; Y = 4.0 } }

              Expect.equal
                  (rejected (sceneInput ViewerCamera.Broadcast (renderFrame [| nanPlayer |] standardBall)))
                  (InvalidFrame "player 1 has a non-finite pose")
                  "a NaN carrier would drive a NaN camera"

              let nanBall = { standardBall with Height = infinity }

              Expect.equal
                  (rejected (sceneInput ViewerCamera.Broadcast (renderFrame looseBallPlayers nanBall)))
                  (InvalidFrame "the ball has a non-finite position")
                  "an infinite ball is refused")

          testCase "a lens on its own target is singular, not a NaN camera" (fun _ ->
              let input =
                  { sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall) with
                      Inspection =
                          Some(ViewerCamera.inspection (Vector3(1.0f, 5.0f, 2.0f)) (Vector3(1.0f, 5.0f, 2.0f)) 40.0f) }

              Expect.equal (SceneBuilder.build input) (Error SingularCamera) "the degenerate lens is named")

          testCase "a lens straight down keeps a valid camera with the far touchline up" (fun _ ->
              let input =
                  { sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall) with
                      Inspection = Some(ViewerCamera.inspection (Vector3(0.0f, 80.0f, 0.0f)) Vector3.Zero 60.0f) }

              let scene = expectBuilt input

              let far =
                  Vector4.Transform(Vector4(0.0f, 0.0f, -20.0f, 1.0f), scene.Camera.ViewProjection)

              let near =
                  Vector4.Transform(Vector4(0.0f, 0.0f, 20.0f, 1.0f), scene.Camera.ViewProjection)

              Expect.isTrue (Single.IsFinite scene.Camera.ViewProjection.M11) "the collinear up vector is replaced"
              Expect.isGreaterThan (far.Y / far.W) (near.Y / near.W) "the far side is the top of the frame")

          testCase "an inspection lens outside (0, 180) degrees is clamped rather than thrown" (fun _ ->
              for degrees in [ 0.0f; -10.0f; 180.0f; 400.0f ] do
                  let input =
                      { sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall) with
                          Inspection = Some(ViewerCamera.inspection (Vector3(0.0f, 10.0f, 30.0f)) Vector3.Zero degrees) }

                  expectBuilt input |> ignore)

          testCase "the wind clock wraps negative and non-finite times into one hour" (fun _ ->
              Expect.floatClose
                  Accuracy.high
                  (SceneBuilder.windPhase -10.0)
                  3590.0
                  "a seek before kick-off wraps forward"

              Expect.floatClose Accuracy.high (SceneBuilder.windPhase 7210.0) 10.0 "hours of play wrap"
              Expect.equal (SceneBuilder.windPhase nan) 0.0 "a NaN clock rests at zero"
              Expect.equal (SceneBuilder.windPhase -infinity) 0.0 "an infinite clock rests at zero")

          testCase "a palette set for another rig is rejected before any placement" (fun _ ->
              let baseInput =
                  sceneInput ViewerCamera.Broadcast (renderFrame carrierPlayers standardBall)

              let input =
                  { baseInput with
                      JointCount = jointCount + 1 }

              match SceneBuilder.build input with
              | Error(InvalidPalettes message) ->
                  Expect.equal
                      message
                      "procedural palette cardinality does not match the canonical rig"
                      "message is stable"
              | other -> failtestf "expected a palette rejection, got %A" other)

          testCase "broadcast camera focus glides smoothly across event jumps and snaps cleanly on seeks" (fun _ ->
              let scratch = SceneBuilder.SceneScratch()

              let goalFrame =
                  { renderFrame looseBallPlayers (ballAt 51.0 0.0) with
                      TimeSeconds = 100.0 }

              let kickOffFrame =
                  { renderFrame looseBallPlayers (ballAt 0.0 0.0) with
                      TimeSeconds = 100.05
                      Restart =
                          ValueSome
                              { Id = 1UL
                                Kind = RestartVisual.KickOff
                                Phase = RestartPhaseVisual.Positioning
                                Home = true
                                Executor = ValueNone
                                SinceSeconds = 100.0
                                Spot = Vector2.zero } }

              let buildAt wallTime frame =
                  match
                      SceneBuilder.buildInto
                          scratch
                          { sceneInput ViewerCamera.Broadcast frame with
                              TimeSeconds = wallTime }
                  with
                  | Ok scene -> scene
                  | Error err -> failtestf "unexpected error: %A" err

              let s0 = buildAt 10.0 goalFrame
              let s1 = buildAt 10.05 kickOffFrame
              // Smooth glide: camera moves toward centre without snapping 51 m in one 50 ms frame.
              let stepX = abs (s1.Camera.Position.X - s0.Camera.Position.X)
              Expect.isGreaterThan stepX 0.2f "camera begins gliding toward the new kickoff focus"
              Expect.isLessThan stepX 12.0f "camera does not teleport 51 m in a single frame"

              // Seek jump (> 1 s frame delta): snaps immediately to the seek target.
              let seekFrame =
                  { kickOffFrame with
                      TimeSeconds = 140.0 }

              let sSeek = buildAt 10.10 seekFrame
              let pureKickOff = expectBuilt (sceneInput ViewerCamera.Broadcast seekFrame)

              Expect.floatClose
                  Accuracy.medium
                  (float sSeek.Camera.Position.X)
                  (float pureKickOff.Camera.Position.X)
                  "a replay seek snaps directly without lagging behind") ]
