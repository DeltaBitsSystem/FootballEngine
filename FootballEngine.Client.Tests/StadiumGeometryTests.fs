module FootballEngine.Client.Tests.StadiumGeometryTests

open System
open System.IO
open System.Numerics
open Expecto
open Fenix.Engine.Core
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Client.Match3D

let private kitDirectory =
    Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "StadiumKit")

// Decoding the shipped kit takes about a second; every case reads the same immutable result.
let private shipped =
    lazy
        (match StadiumKit.load kitDirectory with
         | Ok loaded -> loaded
         | Error error -> failtest error)

let private kit () = fst shipped.Value

/// The largest ground that design reaches, a mid-table one and a village one.
let private giant, second, village =
    Stadium.forCapacity 6 90000, Stadium.forCapacity 31 20000, Stadium.forCapacity 41 5000

let private scenarios = [ "giant", giant; "second", second; "village", village ]

let private identity plan =
    StadiumIdentity.create plan 0xFF1E5AA8u 0xFFF2C230u Array.empty

let private built plan =
    match StadiumGeometry.build (kit ()) (identity plan) with
    | Ok build -> build
    | Error error -> failtest error

/// An orthographic box around the whole site: nothing is culled, so batches can be checked for completeness.
let private everything =
    Matrix4x4.CreateOrthographic(4000.0f, 4000.0f, -4000.0f, 4000.0f)

let private pieceCount (kit: StadiumKitData) (build: StadiumBuild) (id: string) =
    match StadiumKit.pieceIndex kit id with
    | Some index ->
        let struct (_, count) = build.PieceInstances[index]
        count
    | None -> failtest $"kit has no {id}"

/// Independent reference for the WGSL kit transform: glTF y-up piece space -> layout z-up -> renderer y-up.
let private referenceTransform (instance: Vector4) (scale: Vector3) (local: Vector3) =
    let b = Vector3(local.X * scale.X, -local.Z * scale.Y, local.Y * scale.Z)
    let rotation = Matrix4x4.CreateRotationZ(instance.W * MathF.PI / 180.0f)

    let layout =
        Vector3.Transform(b, rotation) + Vector3(instance.X, instance.Y, instance.Z)

    Vector3(layout.X, layout.Z, -layout.Y)

let tests =
    testList
        "FootballEngine.Client.Match3D procedural stadium"
        [ testCase "the kit loads every piece, level and material named by kit.json" (fun _ ->
              let kit, textures = shipped.Value
              Expect.equal kit.Pieces.Length 20 "twenty authored pieces"
              Expect.isTrue (kit.Pieces |> Array.forall (fun piece -> piece.Lods.Length = 3)) "three LODs each"
              Expect.equal textures.Length KitLayers.all.Length "every layer has its textures"

              for index, texture in Array.indexed textures do
                  for data in [ texture.Color; texture.Relief; texture.Surface ] do
                      Expect.equal
                          (data.Width, data.Height, data.Data.Length)
                          (1024, 1024, TextureData.totalBytes Bc7 1024 1024)
                          $"{KitLayers.all[index].Id} can share one array with the rest"

              Expect.equal
                  (Set.ofArray (KitLayers.all |> Array.map _.Id))
                  (Set.ofSeq (
                      Directory.GetFiles(
                          Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "StadiumKit", "Materials")
                      )
                      |> Seq.map Path.GetFileNameWithoutExtension
                  ))
                  "no material is shipped for nobody"

              let lod (id: string) level =
                  kit.Pieces[(StadiumKit.pieceIndex kit id).Value].Lods[level]

              Expect.equal (lod "seat" 0).Blended.Count 0u "seats are opaque"
              Expect.isGreaterThan (lod "railing_glass" 0).Blended.Count 0u "glazed railings blend"
              Expect.isGreaterThan (lod "goal_net" 0).Blended.Count 0u "nets blend through their coverage mask"
              Expect.equal (lod "goal_net" 0).Opaque.Count 0u "a net has no opaque triangles"

              Expect.isLessThan
                  (lod "seat" 2).Opaque.Count
                  ((lod "seat" 0).Opaque.Count / 100u)
                  "distant seats are cheap"

              Expect.isTrue
                  (kit.Vertices
                   |> Array.forall (fun vertex ->
                       vertex.RootIndex = SceneRoot.instanced && vertex.Weights = Vector4.Zero))
                  "kit vertices address the instance table and are never skinned")
          testCase "material ids drop the export prefix and Blender collision suffixes" (fun _ ->
              Expect.equal (StadiumKit.materialId "kit.seat_plastic:club.001") "seat_plastic:club" "suffix"
              Expect.equal (StadiumKit.materialId "kit.painted_steel:charcoal") "painted_steel:charcoal" "prefix"
              Expect.equal (StadiumKit.materialId "glass") "glass" "plain name")
          testCase "walls of brick are laid level, upright and at the size of a brick" (fun _ ->
              let red =
                  KitLayers.tryIndex "brick_red"
                  |> Option.defaultWith (fun () -> failtest "no red brick")

              let surface = uint32 (int StadiumSurface.KitTextured + red)
              let metres = KitLayers.all[red].Metres

              let vertices, indices =
                  Seq.initInfinite (fun seed -> built (Stadium.forCapacity seed 30000))
                  |> Seq.map (fun build -> build.Vertices, build.Indices)
                  |> Seq.find (fun (vertices, _) -> vertices |> Array.exists (fun vertex -> vertex.Surface = surface))

              let mutable edges = 0

              for at in 0..3 .. indices.Length - 3 do
                  let a, b = vertices[int indices[at]], vertices[int indices[at + 1]]

                  if a.Surface = surface && abs a.Normal.Y < 0.01f then
                      let rise = b.Position.Y - a.Position.Y
                      edges <- edges + 1

                      Expect.isLessThan
                          (abs ((b.Uv.Y - a.Uv.Y) * metres - rise))
                          0.01f
                          "the courses follow the height of the wall"

              Expect.isGreaterThan edges 100 "walls were looked at")
          testCase "every layout seat and placed piece becomes exactly one instance" (fun _ ->
              let kit = kit ()

              for name, plan in scenarios do
                  let build = built plan
                  let layout = build.Layout

                  let seats =
                      layout.Stands
                      |> List.sumBy (fun stand ->
                          stand.Tiers
                          |> List.sumBy (fun tier -> (StadiumLayout.seatPositions stand tier).Length))

                  Expect.isGreaterThan seats 0 $"{name} has seats"
                  Expect.equal build.SeatCount seats $"{name} seat count"
                  Expect.equal (pieceCount kit build "seat") seats $"{name} seats on the GPU"

                  for id, placed in layout.Pieces |> List.countBy _.Piece do
                      Expect.equal (pieceCount kit build id) placed $"{name} {id} instances"

                  let total = build.Instances.Length / StadiumGeometry.instanceVectors
                  Expect.equal (build.Instances.Length % StadiumGeometry.instanceVectors) 0 "whole instances"
                  Expect.equal total (seats + layout.Pieces.Length) $"{name} nothing extra")
          testCase "clusters tile the instance table contiguously without mixing pieces" (fun _ ->
              let build = built giant
              let mutable next = 0

              for cluster in build.Clusters do
                  Expect.equal cluster.FirstInstance next "no gap or overlap"
                  let struct (first, count) = build.PieceInstances[cluster.Piece]

                  Expect.isTrue
                      (cluster.FirstInstance >= first
                       && cluster.FirstInstance + cluster.InstanceCount <= first + count)
                      "inside its piece"

                  next <- cluster.FirstInstance + cluster.InstanceCount

              Expect.equal next (build.Instances.Length / StadiumGeometry.instanceVectors) "all instances covered"

              let seatClusters =
                  build.Clusters
                  |> Array.filter (fun cluster -> cluster.Piece = (StadiumKit.pieceIndex (kit ()) "seat").Value)

              Expect.isLessThan seatClusters.Length (build.SeatCount / 20) "seats are grouped into blocks"
              Expect.isLessThan (seatClusters |> Array.map _.Radius |> Array.max) 12.0f "blocks stay local")
          testCase "level of detail follows the kit fromDistance rule" (fun _ ->
              let seat = (kit ()).Pieces[(StadiumKit.pieceIndex (kit ()) "seat").Value]

              for distance, expected in [ 0.0f, 0; 39.9f, 0; 40.0f, 1; 109.0f, 1; 110.0f, 2; 5000.0f, 2 ] do
                  Expect.equal (StadiumGeometry.lodFor seat distance) expected $"{distance} m")
          testCase "per-frame batches draw every instance once and coarsen with distance" (fun _ ->
              let kit = kit ()
              let build = built giant
              let total = build.Instances.Length / StadiumGeometry.instanceVectors

              for eye in
                  [ Vector3(0.0f, 20.0f, 60.0f)
                    Vector3(0.0f, 1.7f, 0.0f)
                    Vector3(4000.0f, 300.0f, 0.0f) ] do
                  let batches = StadiumGeometry.batches kit build eye everything

                  Expect.equal
                      (batches |> Array.sumBy (fun batch -> int batch.InstanceCount))
                      total
                      "each instance once"

              let far =
                  StadiumGeometry.batches kit build (Vector3(4000.0f, 300.0f, 0.0f)) everything

              Expect.isTrue
                  (far |> Array.forall (fun batch -> batch.Lod = 2))
                  "a distant camera sees only the coarsest level"

              Expect.equal
                  far.Length
                  (build.PieceInstances
                   |> Array.filter (fun (struct (_, count)) -> count > 0)
                   |> Array.length)
                  "one merged draw per piece"

              let near = StadiumGeometry.batches kit build (Vector3(0.0f, 1.7f, 0.0f)) everything

              Expect.isTrue
                  (near |> Array.exists (fun batch -> batch.Lod < 2))
                  "the pitch-level camera refines nearby kit")
          testCase "the stands draw every seat and person once, coarser as they shrink in the picture" (fun _ ->
              let kit = kit ()
              let build = built giant
              let seat = (StadiumKit.pieceIndex kit "seat").Value

              let people =
                  match
                      CrowdMesh.load (Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "crowd.bin"))
                  with
                  | Ok crowd -> fst (StandDetail.people crowd)
                  | Error message -> failtest message

              let seats = fst (StandDetail.seats kit seat)

              for levels in [ people; seats ] do
                  Expect.equal levels.Ranges.Length levels.Errors.Length "a mesh for each error"

                  for (finerError, finer), (coarserError, coarser) in
                      Array.zip levels.Errors levels.Ranges |> Array.pairwise do
                      Expect.isGreaterThan coarserError finerError "errors ascend"

                      for kind in 0 .. finer.Length - 1 do
                          Expect.isGreaterThan coarser[kind].Count 0u "nobody vanishes"
                          Expect.isLessThan coarser[kind].Count finer[kind].Count "each step is lighter"

              let drawn pixelsPerMetre =
                  let kitOut, crowdOut = ResizeArray<KitBatch>(), ResizeArray<CrowdBatch>()

                  let view =
                      { SeatPiece = seat
                        Seats = seats
                        People = people
                        PixelsPerMetre = pixelsPerMetre }

                  StadiumGeometry.collectBatches
                      kit
                      build
                      (ValueSome view)
                      (Vector3(0.0f, 20.0f, 40.0f))
                      everything
                      kitOut
                      crowdOut

                  let seatBatches =
                      kitOut |> Seq.filter (fun batch -> batch.Piece = seat) |> Array.ofSeq

                  let mutable triangles = 0L

                  for batch in crowdOut do
                      let range = people.Ranges[batch.Lod][batch.Variant]
                      triangles <- triangles + int64 (range.Count / 3u) * int64 batch.InstanceCount

                  for batch in seatBatches do
                      let range = seats.Ranges[batch.Lod][0]
                      triangles <- triangles + int64 (range.Count / 3u) * int64 batch.InstanceCount

                  let covered =
                      [| for batch in seatBatches do
                             yield! [| batch.FirstInstance .. batch.FirstInstance + batch.InstanceCount - 1u |] |]

                  let seated =
                      [| for batch in crowdOut do
                             yield! [| batch.FirstInstance .. batch.FirstInstance + batch.InstanceCount - 1u |] |]

                  covered, seated, triangles

              let taken = build.Clusters |> Array.sumBy (fun cluster -> Array.sum cluster.Crowd)

              let results = [ 4000.0f; 2000.0f; 500.0f ] |> List.map drawn

              for covered, seated, _ in results do
                  Expect.equal covered.Length build.SeatCount "every seat"
                  Expect.equal (Array.distinct covered).Length build.SeatCount "no seat twice"
                  Expect.equal seated.Length taken "every person"
                  Expect.equal (Array.distinct seated).Length taken "nobody twice"

              for (_, _, larger), (_, _, smaller) in List.pairwise results do
                  Expect.isLessThan smaller larger "a smaller picture asks for fewer triangles")
          testCase "clusters behind the broadcast lens are culled, the stand in front is kept" (fun _ ->
              let kit = kit ()
              let build = built giant

              let frame =
                  ViewerCamera.frame ViewerCamera.Broadcast 1.62f [] (Vector3(0.0f, 1.0f, 0.0f))

              let batches =
                  StadiumGeometry.batches kit build frame.Position (ViewerCamera.viewProjection 1.62f frame)

              let seat = (StadiumKit.pieceIndex kit "seat").Value
              let drawnSeats = batches |> Array.filter (fun batch -> batch.Piece = seat)
              let total = build.SeatCount

              let renderedZ index = -build.Instances[index * 3].Y

              let drawn =
                  [ for batch in drawnSeats do
                        for index in int batch.FirstInstance .. int (batch.FirstInstance + batch.InstanceCount) - 1 ->
                            index ]

              Expect.isLessThan drawn.Length (total * 4 / 5) "the main stand behind the gantry is skipped"

              Expect.isTrue
                  (drawn |> List.forall (fun index -> renderedZ index < frame.Position.Z + 15.0f))
                  "nothing far behind the lens"

              Expect.isTrue (drawn |> List.exists (fun index -> renderedZ index < -40.0f)) "the far stand is drawn")
          testCase "seats face the pitch through the shader's instance transform" (fun _ ->
              let build = built second

              let struct (first, count) =
                  build.PieceInstances[(StadiumKit.pieceIndex (kit ()) "seat").Value]

              for index in first..97 .. first + count - 1 do
                  let place = build.Instances[index * 3]
                  let scale = build.Instances[index * 3 + 1]

                  let origin =
                      referenceTransform place (Vector3(scale.X, scale.Y, scale.Z)) Vector3.Zero
                  // Seat fronts face glTF -Z (Blender +Y), the axis the kit contract says points at the pitch.
                  let front =
                      referenceTransform place (Vector3(scale.X, scale.Y, scale.Z)) (Vector3(0.0f, 0.0f, -1.0f))
                      - origin

                  let toPitch = Vector3(-origin.X, 0.0f, -origin.Z)

                  Expect.isGreaterThan
                      (Vector3.Dot(Vector3.Normalize front, Vector3.Normalize toPitch))
                      0.3f
                      "seat looks inwards"

                  Expect.isGreaterThan origin.Y -0.01f "seats are above ground")
          testCase "seat colours follow the layout scheme and the club colours" (fun _ ->
              let kit = kit ()
              let palette = identity giant

              for seed in [ 1; 2; 3; 4; 5 ] do
                  let plan = Stadium.forCapacity seed 25000
                  let build = built plan

                  let struct (first, count) =
                      build.PieceInstances[(StadiumKit.pieceIndex kit "seat").Value]

                  // Pinned here: reading the implementation's range would let any range pass.
                  let low, high = 0.76f, 0.90f

                  let seats =
                      [| for index in first .. first + count - 1 ->
                             let colour = build.Instances[index * 3 + 2]
                             Vector3(colour.X, colour.Y, colour.Z) |]

                  // Each seat is exactly one club colour scaled by one tone: the hue may not drift.
                  let decode (seat: Vector3) =
                      [ palette.Primary; palette.Secondary ]
                      |> List.choose (fun club ->
                          let tone = seat.X / club.X

                          if
                              tone >= low - 1e-4f
                              && tone <= high + 1e-4f
                              && (seat - club * tone).Length() < 1e-4f
                          then
                              Some(club, tone)
                          else
                              None)
                      |> function
                          | [ found ] -> found
                          | _ -> failtest $"seat colour {seat} is not one toned club colour"

                  let decoded = seats |> Array.map decode
                  let colours = decoded |> Array.map fst |> Array.distinct |> List.ofArray
                  let tones = decoded |> Array.map snd

                  let steps =
                      tones |> Array.pairwise |> Array.map (fun (left, right) -> abs (right - left))
                  // Independent uniform tones differ by a third of the range on average; a gradient by almost nothing.
                  Expect.isGreaterThan (Array.average steps) ((high - low) * 0.25f) "neighbouring shells differ"

                  match build.Layout.Design.SeatColours with
                  | Solid -> Expect.equal colours [ palette.Primary ] "solid uses the primary"
                  | _ ->
                      Expect.equal colours.Length 2 "two-colour schemes"
                      Expect.containsAll colours [ palette.Primary; palette.Secondary ] "both club colours")
          testCase "a pale club seats its crowd on the darker club colour" (fun _ ->
              let palette primary secondary =
                  StadiumIdentity.seatPalette (StadiumIdentity.create giant primary secondary Array.empty)

              let colour packed =
                  StadiumIdentity.linearOfPacked packed Vector3.One

              let white, red, sky = 0xFFFFFFFFu, 0xFFE2353Bu, 0xFF6CACE4u
              Expect.equal (palette white red) (colour red, colour white) "white over red"
              Expect.equal (palette red white) (colour red, colour white) "red keeps its order"

              Expect.equal
                  (palette sky 0xFF000000u)
                  (colour sky, Vector3.Zero)
                  "a light shirt is still the club colour"

              let yellow, cream = 0xFFFFE000u, 0xFFFFF2C0u
              Expect.equal (palette yellow 0xFF000000u) (colour yellow, Vector3.Zero) "yellow is not pale"
              Expect.equal (palette cream red) (colour red, colour cream) "cream is pale"
              Expect.equal (palette white white) (Vector3.One, Vector3.One) "no dark colour to fall back on")
          testCase "a built ground paints a white club's seats like the red club with white second"
          <| fun () ->
              let kit = kit ()
              let white, red = 0xFFFFFFFFu, 0xFFE2353Bu

              let seatTints plan primary secondary =
                  match StadiumGeometry.build kit (StadiumIdentity.create plan primary secondary Array.empty) with
                  | Error error -> failtest error
                  | Ok build ->
                      let struct (first, count) =
                          build.PieceInstances[(StadiumKit.pieceIndex kit "seat").Value]

                      [| for index in first .. first + count - 1 ->
                             let tint = build.Instances[index * 3 + 2]
                             Vector3(tint.X, tint.Y, tint.Z) |]

              for plan in [ giant; village ] do
                  let pale = seatTints plan white red
                  Expect.equal pale (seatTints plan red white) "the same seats either way round"
                  let reddish = pale |> Array.filter (fun tint -> tint.X > tint.Y * 2.0f)
                  Expect.isGreaterThan reddish.Length (pale.Length / 2) "the mass is the dark colour"
          testCase "the crowd takes after the country's own people, older ones gone grey"
          <| fun () ->
              let kit = kit ()

              let local =
                  { PlayerLook.derive LookProfile.neutral (PlayerId 1) with
                      SkinTone = 7
                      HairColour = Auburn }

              match StadiumGeometry.build kit (StadiumIdentity.create village 0xFFFFFFFFu 0xFFE2353Bu [| local |]) with
              | Error error -> failtest error
              | Ok build ->
                  let struct (first, count) =
                      build.PieceInstances[(StadiumKit.pieceIndex kit "seat").Value]

                  let seats =
                      [| for index in first .. first + count - 1 ->
                             struct (build.Instances[index * 3 + 1].W, int build.Instances[index * 3 + 2].W) |]

                  Expect.isTrue
                      (seats |> Array.forall (fun struct (skin, _) -> skin = 6.0f))
                      "skin tones count from the lightest"

                  let share colour =
                      let step = AthleteDress.hairColourStep colour

                      float (
                          seats
                          |> Array.filter (fun struct (_, person) -> person % 16 = step)
                          |> Array.length
                      )
                      / float seats.Length

                  Expect.isTrue (share Grey > 0.10 && share Grey < 0.22) $"grey {share Grey:F2}"
                  Expect.floatClose Accuracy.high (share Grey + share Auburn) 1.0 "nobody else's hair"
                  // The club's white survives beside the red of the seats.
                  Expect.isTrue
                      (seats |> Array.forall (fun struct (_, person) -> person / 16 = (1 <<< 18) - 1))
                      "the club's own colour reaches every spectator"

          testCase "a corner flag flies the club's strong colour: a white club's flag takes its dark second colour"
          <| fun () ->
              let kit = kit ()
              let white, red, blue = 0xFFFFFFFFu, 0xFFE2353Bu, 0xFF1D3F9Au

              let flagTints primary secondary =
                  match StadiumGeometry.build kit (StadiumIdentity.create giant primary secondary Array.empty) with
                  | Error error -> failtest error
                  | Ok build ->
                      let struct (first, count) =
                          build.PieceInstances[(StadiumKit.pieceIndex kit "corner_flag").Value]

                      [ for index in first .. first + count - 1 ->
                            let tint = build.Instances[index * 3 + 2]
                            Vector3(tint.X, tint.Y, tint.Z) ]

              let colour packed =
                  StadiumIdentity.linearOfPacked packed Vector3.One

              Expect.equal (flagTints white red) (List.replicate 4 (colour red)) "a white club flies red"
              Expect.equal (flagTints blue white) (List.replicate 4 (colour blue)) "a blue club flies blue"

          testCase "the corner flag's post and cloth carry wind roles, and the cloth takes the club tint" (fun _ ->
              let kit = kit ()

              let wind id =
                  match kit.Materials[id] with
                  | Flat(_, _, _, _, tinted, wind) -> tinted, wind
                  | other -> failtest $"{id} is {other}, not a flat material"

              Expect.equal (wind "flag_socket") (false, KitWind.Still) "the socket stays in the turf"
              Expect.equal (wind "flag_post") (false, KitWind.Post) "the post bends"
              Expect.equal (wind "flag_cap") (false, KitWind.Post) "the cap rides the post"
              Expect.equal (wind "flag_sleeve") (true, KitWind.Post) "the sleeve rides the post in the club colour"
              Expect.equal (wind "flag_cloth") (true, KitWind.Cloth) "the cloth waves in the club colour"

              let corner = kit.Pieces[(StadiumKit.pieceIndex kit "corner_flag").Value]

              let triangles level =
                  let lod = corner.Lods[level]
                  (lod.Opaque.Count + lod.Blended.Count) / 3u

              Expect.isLessThan (triangles 0) 700u "LOD0 inside the feature sheet's budget"
              Expect.isLessThan (triangles 1) 120u "LOD1 inside budget"
              Expect.isLessThan (triangles 2) 30u "LOD2 inside budget")
          testCase "generation is reproducible and depends on the identity" (fun _ ->
              let a = built second
              let b = built second
              Expect.equal a.Instances b.Instances "same instances"
              Expect.equal a.Indices b.Indices "same stands"

              Expect.notEqual
                  (built (Stadium.forCapacity 32 20000)).Instances
                  a.Instances
                  "another club gets another ground")
          testCase "generated stands have unit normals and sane extents" (fun _ ->
              let build = built giant
              Expect.equal (build.Indices.Length % 3) 0 "triangles"

              let isLeaf at =
                  build.Vertices[int build.Indices[at]].Surface = uint32 StadiumSurface.Foliage

              Expect.isLessThan build.Leaves build.Indices.Length "the town has trees"

              Expect.isTrue
                  (Seq.forall (fun at -> isLeaf at = (at >= build.Leaves)) (seq { 0 .. build.Indices.Length - 1 }))
                  "the leaves, and only they, are drawn as cutouts"

              let isTurf at =
                  match enum<StadiumSurface> (int build.Vertices[int build.Indices[at]].Surface) with
                  | StadiumSurface.TurfLight
                  | StadiumSurface.TurfRunoff -> true
                  | _ -> false

              Expect.isGreaterThan build.Solid 0 "there is a pitch"

              Expect.isTrue
                  (Seq.forall (fun at -> isTurf at = (at < build.Solid)) (seq { 0 .. build.Indices.Length - 1 }))
                  "the turf, and only it, has the ground's pipeline"


              Expect.isTrue
                  (build.Indices |> Array.forall (fun index -> int index < build.Vertices.Length))
                  "indices in range"

              for vertex in build.Vertices do
                  Expect.isLessThan (abs (vertex.Normal.Length() - 1.0f)) 0.001f "unit normal"
                  Expect.isTrue (vertex.Position.Y >= -0.001f && vertex.Position.Y < 80.0f) "between ground and roof"

              // Only the turf skirt reaches the far plane; what belongs to the ground stays on its site.
              for vertex in Array.truncate build.Scenery build.Vertices do
                  if vertex.Surface >= 16u then
                      Expect.isTrue
                          (abs vertex.Position.X < 250.0f && abs vertex.Position.Z < 250.0f)
                          "inside the site"

              // A tread faces up; the tier front faces the pitch.
              let concrete =
                  build.Vertices
                  |> Array.filter (fun vertex -> vertex.Surface >= uint32 StadiumSurface.KitTextured)

              Expect.isTrue
                  (concrete
                   |> Array.exists (fun vertex -> vertex.Normal.Y > 0.99f && vertex.Position.Y > 1.0f))
                  "upward treads")
          testCase "the surround shadow map holds every caster and receiver of the largest generated grounds" (fun _ ->
              // The direction authored with the shipped sky; HdrLightingTests pins it to the environment pack.
              let sun = Vector3.Normalize(Vector3(-0.48f, 0.78f, 0.40f))
              let settings = DirectionalShadow.stadium
              let matrix = DirectionalShadow.surroundViewProjection settings sun
              let halfWidth = settings.Width * settings.SurroundScale / 2.0f
              let halfHeight = settings.Height * settings.SurroundScale / 2.0f
              let depth = settings.FarPlane - 1.0f

              // The four largest grounds of 200 designs, and one with open corners.
              let widest =
                  [ for seed in 1..200 -> Stadium.forCapacity seed 200000 ]
                  |> List.sortByDescending Stadium.capacity
                  |> List.truncate 4

              for plan in village :: widest do
                  let build = built plan

                  let inside (point: Vector3) (radius: float32) =
                      let clip = Vector4.Transform(Vector4(point, 1.0f), matrix)

                      abs clip.X + radius / halfWidth < 1.0f
                      && abs clip.Y + radius / halfHeight < 1.0f
                      && clip.Z - radius / depth > 0.0f
                      && clip.Z + radius / depth < 1.0f

                  let instances =
                      build.Clusters
                      |> Array.filter (fun cluster -> not (inside cluster.Centre cluster.Radius))

                  // The turf skirt runs to the far plane on purpose; nothing above it is built out there.
                  let surfaces =
                      Array.truncate build.Scenery build.Vertices
                      |> Array.filter (fun vertex -> vertex.Surface >= 16u && not (inside vertex.Position 0.0f))

                  Expect.equal instances.Length 0 $"clusters outside for {plan}"
                  Expect.equal surfaces.Length 0 $"stand vertices outside for {plan}")
          testCase
              "the town leaves the ground and the road round it clear and keeps its character as a club builds"
              (fun _ ->
                  let kinds = Collections.Generic.HashSet<StadiumDistrict.Character>()

                  for seed in 1..24 do
                      let build = built (Stadium.forCapacity seed 45000)
                      let own, town = Array.splitAt build.Scenery build.Vertices
                      kinds.Add(StadiumDistrict.characterOf seed) |> ignore

                      let ground =
                          own
                          |> Array.filter (fun vertex -> vertex.Surface >= 16u && vertex.Position.Y > 0.5f)

                      let halfX = ground |> Array.map (fun vertex -> abs vertex.Position.X) |> Array.max
                      let halfZ = ground |> Array.map (fun vertex -> abs vertex.Position.Z) |> Array.max

                      let facades =
                          town
                          |> Array.filter (fun vertex -> vertex.Surface = uint32 StadiumSurface.Facade)

                      Expect.isGreaterThan facades.Length 400 $"seed {seed} has streets of buildings"

                      for vertex in facades do
                          Expect.isTrue
                              (abs vertex.Position.X > halfX + 12.0f || abs vertex.Position.Z > halfZ + 12.0f)
                              $"seed {seed}: no building on the plaza"

                      // A tree or a wall that crept inside would stand on the pitch side of the stands.
                      for vertex in town do
                          if vertex.Surface >= 16u then
                              Expect.isTrue
                                  (abs vertex.Position.X > 60.0f || abs vertex.Position.Z > 45.0f)
                                  $"seed {seed}: nothing of the town by the pitch"

                  Expect.equal kinds.Count 4 "every kind of district is drawn"

                  let small, large =
                      built (Stadium.forCapacity 7 12000), built (Stadium.forCapacity 7 60000)

                  Expect.notEqual small.Scenery large.Scenery "the ground itself did grow")
          testCase "packed club colours decode to linear light with an explicit fallback" (fun _ ->
              let fallback = Vector3(0.5f, 0.25f, 0.125f)
              Expect.equal (StadiumIdentity.linearOfPacked 0u fallback) fallback "no kit colour"
              Expect.equal (StadiumIdentity.linearOfPacked 0xFFFFFFFFu fallback) Vector3.One "white"
              Expect.equal (StadiumIdentity.linearOfPacked 0xFF000000u fallback) Vector3.Zero "black is a real colour"
              let mid = StadiumIdentity.linearOfPacked 0xFF808080u fallback
              Expect.floatClose Accuracy.medium (float mid.X) 0.2158605 "sRGB 128 is 21.6 % linear")
          testCase "GoalNetCloth simulates wind and ball impact while keeping frame edges pinned" (fun _ ->
              let clothOpt = GoalNetBuilder.tryBuildFromKit (kit ())
              Expect.isSome clothOpt "goal_net piece builds into a cloth simulation"
              let cloth = clothOpt.Value
              Expect.isGreaterThan cloth.ParticleCount 200 "both goals have cloth particles"
              Expect.isGreaterThan cloth.ConstraintCount 400 "mesh edges form distance constraints"

              let pinnedCount = cloth.Pinned |> Array.filter id |> Array.length
              let freeCount = cloth.ParticleCount - pinnedCount
              Expect.isGreaterThan pinnedCount 40 "posts, crossbar, stanchions and ground rail are pinned"
              Expect.isGreaterThan freeCount 100 "interior cloth panels move freely"

              // 1. Wind gently billows free particles while pinned vertices stay fixed.
              let noPlayers = [||]
              let farBall = Vector3(0.0f, 0.11f, 0.0f)

              for step in 1..20 do
                  cloth.Step(0.016f, float32 step * 0.05f, farBall, 0.11f, noPlayers, 0)

              let maxPinnedMove =
                  Array.init cloth.ParticleCount (fun i ->
                      if cloth.Pinned[i] then
                          Vector3.Distance(cloth.ParticlePositions[i], cloth.RestPositions[i])
                      else
                          0.0f)
                  |> Array.max

              let maxWindMove =
                  Array.init cloth.ParticleCount (fun i ->
                      if not cloth.Pinned[i] then
                          Vector3.Distance(cloth.ParticlePositions[i], cloth.RestPositions[i])
                      else
                          0.0f)
                  |> Array.max

              Expect.isLessThan maxPinnedMove 0.0001f "pinned edge vertices never detach from the goal frame"
              Expect.isGreaterThan maxWindMove 0.002f "stadium wind visibly ripples free net panels"

              // 2. A fast shot crashing into the right goal's back net bulges it outward and stays stable.
              cloth.Reset()
              let startBall = Vector3(52.5f, 1.4f, 0.0f)
              cloth.Step(0.016f, 0.0f, startBall, 0.11f, noPlayers, 0)

              for step in 1..10 do
                  let bx = 52.5f + float32 step * 0.22f
                  cloth.Step(0.016f, float32 step * 0.016f, Vector3(bx, 1.4f, 0.0f), 0.11f, noPlayers, 0)

              let maxImpactBulge =
                  Array.init cloth.ParticleCount (fun i ->
                      if not cloth.Pinned[i] && cloth.RestPositions[i].X > 52.5f then
                          cloth.ParticlePositions[i].X - cloth.RestPositions[i].X
                      else
                          0.0f)
                  |> Array.max

              Expect.isGreaterThan maxImpactBulge 0.05f "ball impact visibly bulges the back net outward"

              Expect.isTrue
                  (cloth.Vertices
                   |> Array.forall (fun v ->
                       Single.IsFinite v.Position.X
                       && Single.IsFinite v.Position.Y
                       && Single.IsFinite v.Position.Z
                       && v.Position.Y >= 0.01f))
                  "all simulated net vertices remain finite and above the turf") ]
