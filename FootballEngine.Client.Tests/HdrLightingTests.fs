module FootballEngine.Client.Tests.HdrLightingTests

open System
open System.IO
open System.Numerics
open System.Security.Cryptography
open System.Text.Json.Nodes
open Expecto
open FootballEngine.Client.Match3D

let private directory =
    Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "Lighting")

let private daylight =
    { ExposureStops = -0.35f
      EnvironmentIntensity = 0.65f
      SunDirection = Vector3.Normalize(Vector3(-0.48f, 0.78f, 0.40f))
      SunRadiance = Vector3(3.2f, 3.0912f, 2.88f) }

let private withPack action =
    let target =
        Path.Combine(Path.GetTempPath(), "football-hdr-test-" + Guid.NewGuid().ToString("N"))

    Directory.CreateDirectory target |> ignore

    try
        for name in [ "manifest.json"; "environment.bin"; "brdf.bin"; "sky.bin" ] do
            File.Copy(Path.Combine(directory, name), Path.Combine(target, name))

        action target
    finally
        Directory.Delete(target, true)

let private withStadium action =
    withPack (fun target ->
        let lighting = Path.Combine(target, "Lighting")
        Directory.CreateDirectory lighting |> ignore

        for name in [ "manifest.json"; "environment.bin"; "brdf.bin"; "sky.bin" ] do
            File.Move(Path.Combine(target, name), Path.Combine(lighting, name))

        let sidecar =
            JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName directory, "stadium.environment.json")))

        sidecar["environmentDirectory"] <- JsonValue.Create("Lighting")
        let path = Path.Combine(target, "stadium.environment.json")
        File.WriteAllText(path, sidecar.ToJsonString())
        action path path)

let tests =
    testList
        "HdrLighting"
        [ testCase "daylight settings are explicit and physically admissible" (fun _ ->
              Expect.isOk (HdrLighting.validate daylight) "canonical daylight"

              for settings in
                  [ { daylight with
                        ExposureStops = Single.NaN }
                    { daylight with ExposureStops = 17.0f }
                    { daylight with
                        EnvironmentIntensity = -1.0f }
                    { daylight with
                        SunRadiance = Vector3(Single.PositiveInfinity) }
                    { daylight with
                        SunDirection = Vector3.Zero }
                    { daylight with
                        SunDirection = -Vector3.UnitY } ] do
                  Expect.isError (HdrLighting.validate settings) "invalid lighting cannot upload")
          testCase "tone mapping preserves black and compresses HDR highlights instead of clipping at one" (fun _ ->
              Expect.equal (HdrLighting.toneMap 0.0f 0.0f) 0.0f "black stays black"

              let values =
                  [ 0.01f; 0.18f; 1.0f; 2.0f; 4.0f; 8.0f ] |> List.map (HdrLighting.toneMap 0.0f)

              for a, b in List.pairwise values do
                  Expect.isLessThan a b "HDR highlights remain ordered after display mapping"

              Expect.isLessThan (HdrLighting.toneMap 0.0f 1.0f) 1.0f "headroom above diffuse white"

              Expect.floatClose
                  Accuracy.medium
                  (float (HdrLighting.toneMap 0.0f 1.0f))
                  0.8037974684
                  "reference fitted curve")
          testCase "one exposure stop doubles scene radiance only before tone mapping" (fun _ ->
              for radiance in [ 0.02f; 0.18f; 1.0f; 3.0f ] do
                  Expect.floatClose
                      Accuracy.medium
                      (float (HdrLighting.toneMap 1.0f radiance))
                      (float (HdrLighting.toneMap 0.0f (radiance * 2.0f)))
                      "exposure definition")
          testCase "display transfer is an sRGB round trip not an approximate gamma" (fun _ ->
              for value in [ 0.0f; 0.003f; 0.04f; 0.18f; 0.5f; 1.0f ] do
                  Expect.floatClose
                      Accuracy.medium
                      (float (value |> HdrLighting.srgbToLinear |> HdrLighting.linearToSrgb))
                      (float value)
                      "single decode then encode")
          testCase "offline IBL contains diffuse convolution, six roughness layers and HDR samples" (fun _ ->
              match HdrLighting.loadEnvironment directory with
              | Error error -> failtest error
              | Ok pack ->
                  Expect.equal
                      (pack.Width, pack.Height, pack.Layers, pack.LutSize)
                      (128, 64, 7, 128)
                      "authoritative pack dimensions"

                  Expect.equal
                      (pack.SkyWidth, pack.SkyHeight, pack.Sky.Length)
                      (2048, 1024, 2048 * 1024 * 8)
                      "original visible sky is separate from low-resolution IBL"

                  Expect.isLessThan
                      (Vector3.Distance(pack.SunDirection, daylight.SunDirection))
                      0.0001f
                      "authored sun and geometry shadows agree"

                  let samples =
                      [| for offset in 0..2 .. pack.Environment.Length - 2 ->
                             BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(pack.Environment, offset))
                             |> float32 |]

                  Expect.isTrue
                      (samples |> Array.forall (fun value -> Single.IsFinite value && value >= 0.0f))
                      "finite positive radiance"

                  Expect.isGreaterThan (Array.max samples) 1.0f "pack is floating HDR, not an LDR image renamed HDR"
                  let layerBytes = pack.Width * pack.Height * 8

                  Expect.notEqual
                      pack.Environment[.. layerBytes - 1]
                      pack.Environment[layerBytes * 5 .. layerBytes * 6 - 1]
                      "roughness changes reflected radiance")
          testCase "tampered HDR radiance cannot enter the renderer" (fun _ ->
              withPack (fun target ->
                  let path = Path.Combine(target, "environment.bin")
                  let bytes = File.ReadAllBytes path
                  bytes[0] <- bytes[0] ^^^ 1uy
                  File.WriteAllBytes(path, bytes)
                  Expect.isError (HdrLighting.loadEnvironment target) "SHA-256 protects pack"))
          testCase "nonfinite half floats are rejected even with matching integrity hash" (fun _ ->
              withPack (fun target ->
                  let path = Path.Combine(target, "environment.bin")
                  let bytes = File.ReadAllBytes path
                  bytes[0] <- 0uy
                  bytes[1] <- 0x7Cuy
                  File.WriteAllBytes(path, bytes)
                  let manifestPath = Path.Combine(target, "manifest.json")
                  let manifest = JsonNode.Parse(File.ReadAllText manifestPath)
                  manifest.["files"].[0].["sha256"] <- JsonValue.Create(Convert.ToHexString(SHA256.HashData bytes))
                  File.WriteAllText(manifestPath, manifest.ToJsonString())
                  Expect.isError (HdrLighting.loadEnvironment target) "infinite scene radiance cannot propagate"))
          testCase "truncated BRDF and incompatible layout fail without a legacy fallback" (fun _ ->
              withPack (fun target ->
                  File.WriteAllBytes(Path.Combine(target, "brdf.bin"), [| 0uy |])
                  Expect.isError (HdrLighting.loadEnvironment target) "truncated BRDF")

              withPack (fun target ->
                  let path = Path.Combine(target, "manifest.json")
                  let manifest = JsonNode.Parse(File.ReadAllText path)
                  manifest["schema"] <- JsonValue.Create(0)
                  File.WriteAllText(path, manifest.ToJsonString())
                  Expect.isError (HdrLighting.loadEnvironment target) "old layout is not retained"))
          testCase "malformed numeric metadata returns an error instead of escaping the asset boundary" (fun _ ->
              for field, value in [ "width", "2147483648"; "width", "1.5"; "sunDirection", "[1e1000, 0, 0]" ] do
                  withPack (fun target ->
                      let path = Path.Combine(target, "manifest.json")
                      let manifest = JsonNode.Parse(File.ReadAllText path)
                      manifest[field] <- JsonNode.Parse value
                      File.WriteAllText(path, manifest.ToJsonString())
                      Expect.isError (HdrLighting.loadEnvironment target) "invalid metadata is a structured failure"))
          testCase "duplicate and unknown texture entries are rejected without choosing a fallback" (fun _ ->
              for extra in [ "environment.bin"; "unknown.bin" ] do
                  withPack (fun target ->
                      let path = Path.Combine(target, "manifest.json")
                      let manifest = JsonNode.Parse(File.ReadAllText path)
                      let entry = (manifest["files"][0]).DeepClone()
                      entry["path"] <- JsonValue.Create extra
                      (manifest["files"].AsArray()).Add entry
                      File.WriteAllText(path, manifest.ToJsonString())
                      Expect.isError (HdrLighting.loadEnvironment target) "one authoritative entry per texture"))
          testCase "directional shadow volume covers both goals and all pitch corners" (fun _ ->
              let matrix =
                  DirectionalShadow.viewProjection DirectionalShadow.stadium daylight.SunDirection

              for x in [ -55.0f; 0.0f; 55.0f ] do
                  for z in [ -36.0f; 0.0f; 36.0f ] do
                      let clip = Vector4.Transform(Vector4(x, 0.0f, z, 1.0f), matrix)
                      Expect.isLessThan (abs clip.X) clip.W "horizontal shadow coverage"
                      Expect.isLessThan (abs clip.Y) clip.W "vertical shadow coverage"
                      Expect.isGreaterThan clip.Z 0.0f "WebGPU near depth is zero"
                      Expect.isLessThan clip.Z clip.W "WebGPU far depth is one")
          testCase "the moving casters' map holds the ground the camera sees, finer the closer it looks" (fun _ ->
              let settings = DirectionalShadow.stadium
              let light = daylight.SunDirection
              let scratch = DirectionalShadow.movingScratch ()

              let camera (eye: Vector3) (target: Vector3) =
                  Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY)
                  * Matrix4x4.CreatePerspectiveFieldOfView(0.5f, 16.0f / 9.0f, 0.1f, 400.0f)

              let texel (matrix: Matrix4x4) =
                  2.0f
                  / (Vector3(matrix.M11, matrix.M21, matrix.M31).Length()
                     * float32 settings.MovingResolution)

              let inside (matrix: Matrix4x4) (point: Vector3) =
                  let clip = Vector4.Transform(Vector4(point, 1.0f), matrix)
                  abs clip.X <= 1.0f && abs clip.Y <= 1.0f && clip.Z > 0.0f && clip.Z < 1.0f

              let views =
                  [ "close", Vector3(3.0f, 6.0f, -9.0f), Vector3.Zero
                    "broadcast", Vector3(0.0f, 20.0f, -60.0f), Vector3.Zero
                    "low, at the horizon", Vector3(0.0f, 1.5f, -40.0f), Vector3(0.0f, 1.5f, 0.0f)
                    "from above", Vector3(0.0f, 180.0f, -1.0f), Vector3.Zero ]

              for name, eye, target in views do
                  let view = camera eye target
                  let matrix = DirectionalShadow.movingViewProjection settings light scratch view

                  let seen =
                      [ for x in -58.0f .. 2.0f..58.0f do
                            for z in -40.0f .. 2.0f..40.0f do
                                let clip = Vector4.Transform(Vector4(x, 0.0f, z, 1.0f), view)

                                if clip.W > 0.2f && abs clip.X < clip.W && abs clip.Y < clip.W then
                                    Vector3(x, 0.0f, z) ]

                  Expect.isNonEmpty seen name

                  for ground in seen do
                      Expect.isTrue (inside matrix ground) $"{name}: the grass at {ground} receives shadows"
                      Expect.isTrue (inside matrix (ground + Vector3.UnitY * 1.9f)) $"{name}: so does a head there"
                      Expect.isTrue (inside matrix (ground + light * 40.0f)) $"{name}: a high ball reaches it"

                  Expect.isLessThan (texel matrix) 0.045f $"{name}: never coarser than the pitch map was"

              let at eye =
                  DirectionalShadow.movingViewProjection settings light scratch (camera eye Vector3.Zero)
                  |> texel

              Expect.isLessThan (at (Vector3(3.0f, 6.0f, -9.0f))) 0.012f "a boot spans ten texels close up"
              // A camera that sees no grass still gets a usable matrix.
              let away =
                  DirectionalShadow.movingViewProjection
                      settings
                      light
                      scratch
                      (camera (Vector3(0.0f, 20.0f, 0.0f)) (Vector3(0.0f, 60.0f, 1.0f)))

              Expect.isTrue (Single.IsFinite(away.GetDeterminant()) && away.M11 = away.M11) "finite")
          testCase "the weather the engine drew decides the light" (fun _ ->
              let day: SunState =
                  { Direction = daylight.SunDirection
                    Radiance = daylight.SunRadiance
                    EnvironmentIntensity = daylight.EnvironmentIntensity
                    Night = 0.0f
                    Cloud = 0.0f
                    Wet = 0.0f
                    Rain = 0.0f }

              let neutral = FootballEngine.Core.Match.MatchEnvironment.neutral
              let sky = MatchSky.ofEnvironment day
              Expect.equal (sky neutral) day "a dry afternoon is the authored day"
              Expect.equal (sky { neutral with Moisture = 0.39 }) day "damp ground is not rain"

              let rain = sky { neutral with Moisture = 0.4 }
              Expect.equal rain.Direction day.Direction "the sun has not moved"
              Expect.isLessThan rain.Radiance.X (day.Radiance.X * 0.5f) "clouds hide it"
              Expect.isGreaterThan rain.Rain 0.0f "and it falls"

              Expect.isGreaterThan
                  (sky { neutral with Moisture = 1.0 }).Rain
                  rain.Rain
                  "wetter ground comes from heavier rain"

              let night = sky { neutral with Night = true }
              Expect.equal (struct (night.Night, night.Rain, night.Cloud)) (struct (1.0f, 0.0f, 0.0f)) "a clear night"
              Expect.notEqual night.Direction day.Direction "a lamp, not the sun"

              // The shader draws the other three corners; together the four stand in a rectangle around the pitch.
              let source = ViewerShaders.source "EnvironmentLighting" |> Option.defaultValue ""
              let lamps = source.Substring(source.IndexOf "FAR_LAMPS")

              let corners =
                  [ for m in
                        System.Text.RegularExpressions.Regex.Matches(
                            lamps.Substring(0, lamps.IndexOf ';'),
                            @"\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)"
                        ) do
                        let part (i: int) =
                            Single.Parse(m.Groups[i].Value, Globalization.CultureInfo.InvariantCulture)

                        Vector3(part 1, part 2, part 3) ]

              Expect.hasLength corners 3 "three lamps in the shader"

              let total = List.fold (+) night.Direction corners
              Expect.isLessThan (abs total.X + abs total.Z) 0.001f "one lamp in each corner"

              for lamp in corners do
                  Expect.floatClose Accuracy.low (float (lamp.Length())) 1.0 "a direction"
                  Expect.floatClose Accuracy.low (float lamp.Y) (float night.Direction.Y) "all as high")
          testCase "caster and receiver use the configured surround extent" (fun _ ->
              let read (name: string) =
                  ViewerShaders.source (Path.GetFileNameWithoutExtension name)
                  |> Option.defaultWith (fun () -> failtest name)

              let scale =
                  sprintf "const SURROUND_SCALE = %.1f;" DirectionalShadow.stadium.SurroundScale

              Expect.stringContains (read "ShadowLighting.wgsl") scale "receiver extent"
              Expect.stringContains (read "StadiumScene.wgsl") "clip.xy / SURROUND_SCALE" "caster extent")
          testCase "the surround matrix is the pitch clip position over the scale the shader divides by" (fun _ ->
              let settings = DirectionalShadow.stadium
              let pitch = DirectionalShadow.viewProjection settings daylight.SunDirection

              let surround =
                  DirectionalShadow.surroundViewProjection settings daylight.SunDirection

              for point in [ Vector3(150.0f, 40.0f, -120.0f); Vector3(-30.0f, 2.0f, 14.0f) ] do
                  let near = Vector4.Transform(Vector4(point, 1.0f), pitch)
                  let wide = Vector4.Transform(Vector4(point, 1.0f), surround)
                  Expect.floatClose Accuracy.medium (float (near.X / settings.SurroundScale)) (float wide.X) "x"
                  Expect.floatClose Accuracy.medium (float (near.Y / settings.SurroundScale)) (float wide.Y) "y"
                  Expect.floatClose Accuracy.medium (float near.Z) (float wide.Z) "one depth range")
          testCase "only the stadium receives the bowl's bounce" (fun _ ->
              let read (name: string) =
                  ViewerShaders.source (Path.GetFileNameWithoutExtension name)
                  |> Option.defaultWith (fun () -> failtest name)

              for name in [ "AthleteSurface.wgsl"; "MatchBallSurface.wgsl"; "PitchSurface.wgsl" ] do
                  let source = read name
                  Expect.stringContains source "OPEN_AIR" name
                  Expect.isFalse (source.Contains "IN_BOWL") name

              let scene = read "StadiumScene.wgsl"
              Expect.stringContains scene "var bowl = IN_BOWL;" "the kit receives it"

              Expect.stringContains
                  scene
                  "sunlightVisibility(input.world, normal), bowl) + emitted"
                  "and is lit with it"

              // The town stands outside the bowl: its walls and trees are the only kit surfaces that opt out.
              let openSurfaces =
                  scene.Split "input.surface == "
                  |> Array.filter _.Contains("bowl = OPEN_AIR;")
                  |> Array.map (fun branch -> branch.Substring(0, branch.IndexOf ' '))

              Expect.equal openSurfaces [| "FACADE"; "FOLIAGE" |] "only the town is in the open"
              let lighting = read "EnvironmentLighting.wgsl"
              Expect.stringContains lighting "const OPEN_AIR: f32 = 0.0;" "no bounce in the open"
              Expect.stringContains lighting "const IN_BOWL: f32 = 1.0;" "full bounce in the bowl")
          testCase "shadow depth orders occluders toward the light before their receivers" (fun _ ->
              let direction = daylight.SunDirection
              let matrix = DirectionalShadow.viewProjection DirectionalShadow.stadium direction
              let receiver = Vector4.Transform(Vector4(0.0f, 0.0f, 0.0f, 1.0f), matrix)
              let occluder = Vector4.Transform(Vector4(direction * 2.0f, 1.0f), matrix)
              Expect.isLessThan occluder.Z receiver.Z "comparison shadow depth convention")
          testCase "shadow matrix stays finite for lights parallel to either basis axis" (fun _ ->
              for direction in [ Vector3.UnitZ; -Vector3.UnitZ; Vector3.UnitY; Vector3.UnitX ] do
                  let m = DirectionalShadow.viewProjection DirectionalShadow.stadium direction

                  let values =
                      [| m.M11
                         m.M12
                         m.M13
                         m.M14
                         m.M21
                         m.M22
                         m.M23
                         m.M24
                         m.M31
                         m.M32
                         m.M33
                         m.M34
                         m.M41
                         m.M42
                         m.M43
                         m.M44 |]

                  Expect.isTrue (values |> Array.forall Single.IsFinite) "no degenerate light basis")
          testCase "all viewer lenses produce finite projections across pitch and viewport shapes" (fun _ ->
              for mode in ViewerCamera.all do
                  for aspect in [ 0.7f; 1.5f; 16.0f / 9.0f; 2.4f ] do
                      for focus in [ Vector3.Zero; Vector3(-50.0f, 1.0f, -32.0f); Vector3(50.0f, 1.0f, 32.0f) ] do
                          let frame = ViewerCamera.frame mode aspect [] focus
                          let matrix = ViewerCamera.viewProjection aspect frame
                          let clip = Vector4.Transform(Vector4(frame.Target, 1.0f), matrix)
                          Expect.isGreaterThan frame.Position.Y 0.0f "camera remains above the playing surface"
                          Expect.isTrue (Single.IsFinite clip.W && clip.W > 0.0f) "finite forward projection"
                          Expect.isLessThan (abs (clip.X / clip.W)) 0.001f "target stays on optical axis"
                          Expect.isLessThan (abs (clip.Y / clip.W)) 0.001f "target stays on optical axis")
          testCase "the near roof stays out of every shape of picture"
          <| fun _ ->
              let hidden = ResizeArray()

              for seed in 1..12 do
                  for seats in [ 5000; 12000; 25000; 45000; 200000 ] do
                      let layout =
                          StadiumLayout.generate (FootballEngine.Domain.Stadium.forCapacity seed seats)

                      let main = layout.Stands |> List.find _.Main

                      if main.Roofed then
                          let front = StadiumLayout.roofFront main
                          let line = abs (snd main.Start)
                          let obstacles = StadiumLayout.sightObstacles layout

                          for aspect in [ 1.0f; 1.25f; 1.5f; 1.78f; 2.4f ] do
                              for z in [ -34.0f; 0.0f; 15.0f; 25.0f; 34.0f ] do
                                  let frame =
                                      ViewerCamera.frame
                                          ViewerCamera.Broadcast
                                          aspect
                                          obstacles
                                          (Vector3(-45.0f, 0.5f, z))

                                  let mutable inverse = Matrix4x4.Identity

                                  Matrix4x4.Invert(ViewerCamera.viewProjection aspect frame, &inverse) |> ignore

                                  let lens = float frame.Position.Z - line
                                  let mutable covered = 0

                                  for column in -4 .. 4 do
                                      for row in -4 .. 4 do
                                          let ahead =
                                              Vector4.Transform(
                                                  Vector4(float32 column / 4.0f, float32 row / 4.0f, 0.5f, 1.0f),
                                                  inverse
                                              )

                                          let ray = Vector3(ahead.X, ahead.Y, ahead.Z) / ahead.W - frame.Position
                                          let slope = float (ray.Y / -ray.Z)

                                          let crosses =
                                              if ray.Z >= 0.0f then
                                                  lens > front
                                              else
                                                  seq { front .. 0.5 .. lens }
                                                  |> Seq.exists (fun offset ->
                                                      let height = float frame.Position.Y + slope * (lens - offset)
                                                      let roof = StadiumLayout.roofHeight main offset
                                                      let over = StadiumLayout.roofHeight main lens
                                                      (height > roof) <> (float frame.Position.Y > over))

                                          if crosses then
                                              covered <- covered + 1

                                  if covered > 0 then
                                      hidden.Add(seed, seats, aspect, z, covered, frame.Position)

              Expect.isEmpty hidden $"the roof covers part of {hidden.Count} pictures of 81 points"
          testCase "the main stand's roof never covers the picture, and the lens glides over it" (fun _ ->
              let aspect = 16.0f / 9.0f

              for seed in 1..12 do
                  for seats in [ 5000; 12000; 25000; 45000; 200000 ] do
                      let layout =
                          StadiumLayout.generate (FootballEngine.Domain.Stadium.forCapacity seed seats)

                      let main = layout.Stands |> List.find _.Main
                      let front = StadiumLayout.roofFront main
                      let line = abs (snd main.Start)
                      let obstacles = StadiumLayout.sightObstacles layout

                      let frames =
                          [| for step in 0..200 ->
                                 let focus = Vector3(20.0f, 0.5f, -34.0f + 0.34f * float32 step)
                                 ViewerCamera.frame ViewerCamera.Broadcast aspect obstacles focus |]

                      for frame in frames do
                          let matrix = ViewerCamera.viewProjection aspect frame
                          let height = float frame.Position.Y
                          let offset = float frame.Position.Z - line
                          let above = height > StadiumLayout.roofHeight main front

                          if offset > front && not above then
                              Expect.isGreaterThan
                                  (StadiumLayout.roofHeight main offset - height)
                                  3.5
                                  $"seed {seed}, {seats} seats: the lens is in the girders"

                              for tier in main.Tiers do
                                  if offset > tier.FrontOffset - 1.0 && offset < tier.BackOffset then
                                      Expect.isGreaterThan
                                          (height
                                           - tier.BaseHeight
                                           - (offset - tier.FrontOffset) * tier.Riser / tier.RowDepth)
                                          2.5
                                          $"seed {seed}, {seats} seats: the lens is in the crowd"

                          if main.Roofed && above then
                              for x in -40.0f .. 10.0f..40.0f do
                                  let edge =
                                      Vector3(
                                          x + frame.Position.X,
                                          float32 (StadiumLayout.roofHeight main front),
                                          float32 (line + front)
                                      )

                                  let clip = Vector4.Transform(Vector4(edge, 1.0f), matrix)

                                  let seen = clip.W > 0.0f && abs clip.X < clip.W && abs clip.Y < clip.W

                                  Expect.isFalse seen $"seed {seed}, {seats} seats: the roof is in the picture"

                      for a, b in Array.pairwise frames do
                          Expect.isLessThan (Vector3.Distance(a.Position, b.Position)) 1.6f "no jump")
          testCase "tactical camera retains the complete pitch rather than following the carrier" (fun _ ->
              let aspect = 16.0f / 9.0f
              let first = ViewerCamera.frame ViewerCamera.Tactical aspect [] Vector3.Zero

              let second =
                  ViewerCamera.frame ViewerCamera.Tactical aspect [] (Vector3(45.0f, 1.0f, 30.0f))

              Expect.equal first second "fixed tactical reference"
              let matrix = ViewerCamera.viewProjection aspect first

              for x in [ -52.5f; 52.5f ] do
                  for z in [ -34.0f; 34.0f ] do
                      let clip = Vector4.Transform(Vector4(x, 0.0f, z, 1.0f), matrix)
                      Expect.isLessThan (abs clip.X) clip.W "entire pitch width is visible"
                      Expect.isLessThan (abs clip.Y) clip.W "entire pitch length is visible")
          testCase "stadium package supplies the authored lighting rather than a runtime duplicate" (fun _ ->
              let sidecar =
                  Path.Combine(Path.GetDirectoryName directory, "stadium.environment.json")

              match StadiumEnvironment.load sidecar with
              | Error error -> failtest error
              | Ok package ->
                  Expect.isOk (HdrLighting.validate package.Settings) "authored lighting is admissible"
                  Expect.equal package.Settings.SunDirection package.Environment.SunDirection "one solar direction"
                  Expect.floatClose Accuracy.medium (float package.Settings.ExposureStops) -0.05 "authored exposure"

                  Expect.floatClose
                      Accuracy.medium
                      (float package.Settings.SunRadiance.Y)
                      3.0912
                      "cloud sun and runtime sun agree")
          testCase "missing sidecar does not silently load default lighting" (fun _ ->
              withStadium (fun asset sidecar ->
                  File.Delete sidecar
                  Expect.isError (StadiumEnvironment.load asset) "no default or old-format fallback"))
          testCase "sidecar cannot redirect assets outside its package" (fun _ ->
              for directoryName in [ ".."; "."; "../outside"; "/tmp/outside"; "Lighting\\escape"; "C:\\outside" ] do
                  withStadium (fun asset path ->
                      let sidecar = JsonNode.Parse(File.ReadAllText path)
                      sidecar["environmentDirectory"] <- JsonValue.Create directoryName
                      File.WriteAllText(path, sidecar.ToJsonString())
                      Expect.isError (StadiumEnvironment.load asset) "portable relative folder only"))
          testCase "sidecar validates schema vectors numbers and manifest binding" (fun _ ->
              for field, value in
                  [ "schema", "1"
                    "exposureStops", "17"
                    "environmentIntensity", "-1"
                    "sunDirection", "[0, 1, 0]"
                    "sunDirection", "[0, 1, 0, 0]"
                    "sunRadiance", "[1e1000, 1, 1]"
                    "sunRadiance", "[-1, 1, 1]"
                    "environmentManifestSha256", "\"invalid\"" ] do
                  withStadium (fun asset path ->
                      let sidecar = JsonNode.Parse(File.ReadAllText path)
                      sidecar[field] <- JsonNode.Parse value
                      File.WriteAllText(path, sidecar.ToJsonString())
                      Expect.isError (StadiumEnvironment.load asset) $"invalid authored metadata: {field}"))
          testCase "IBL rejects wrong coordinate color and solar energy contracts" (fun _ ->
              for field, value in
                  [ "schema", "2"
                    "projection", "\"z-up\""
                    "colorSpace", "\"acescg\""
                    "diffuseEncoding", "\"irradiance\""
                    "solarDisc", "\"included-in-ibl\"" ] do
                  withPack (fun target ->
                      let path = Path.Combine(target, "manifest.json")
                      let manifest = JsonNode.Parse(File.ReadAllText path)
                      manifest[field] <- JsonNode.Parse value
                      File.WriteAllText(path, manifest.ToJsonString())
                      Expect.isError (HdrLighting.loadEnvironment target) $"unsupported contract: {field}"))
          testCase "missing lighting reports a structured error" (fun _ ->
              Expect.isError
                  (HdrLighting.loadEnvironment (Path.Combine(directory, "missing")))
                  "no silent flat lighting") ]
