module FootballEngine.Client.Tests.AthleteShapeTests

open System
open System.IO
open System.Numerics
open System.Text.Json
open Expecto
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Client.Animation
open FootballEngine.Client.Match3D

let private assets = Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer")

let private character =
    lazy
        (match CharacterAsset.load (Path.Combine(assets, "player.glb")) with
         | Ok asset -> asset
         | Error error -> failtestf "first-party character failed validation: %s" error)

/// The vertices a mesh of the pack covers, read from the manifest rather than from the code under test.
let private vertexRange (node: string) =
    use document =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, "player-motion.json")))

    let blocks =
        document.RootElement.GetProperty("shapes").GetProperty("blocks").EnumerateArray()
        |> Seq.filter (fun block -> block.GetProperty("node").GetString() = node)
        |> Seq.map (fun block -> block.GetProperty("first").GetInt32(), block.GetProperty("count").GetInt32())
        |> Seq.toArray

    blocks |> Array.map fst |> Array.min, blocks |> Array.sumBy snd

let private skin = lazy (vertexRange "FE Skin")
let private shirt = lazy (vertexRange "FE Jersey")

let private physique height weight strength age : PlayerPhysique =
    { HeightCm = height
      WeightKg = weight
      Strength = strength
      Age = age }

let private average = physique 180 75 12 26

let private build id physique =
    let asset = character.Value
    AthleteShape.build asset.Shapes asset.Surface asset.Rig (PlayerId id) physique

let private positions (body: AthleteBody) = body.Vertices |> Array.map _.Position

/// Breadth and depth of the shirt round the waist together: the skin under it is not drawn, and a shirt hanging from
/// the chest shows a belly in front long before it shows one at the sides. The sleeves reach that low too, out wide.
let private waist (body: AthleteBody) =
    let first, count = shirt.Value

    let ring =
        Array.sub (positions body) first count
        |> Array.filter (fun v -> v.Y > 1.02f && v.Y < 1.12f && abs v.X < 0.21f)

    let across (axis: Vector3 -> float32) =
        Array.max (Array.map axis ring) - Array.min (Array.map axis ring)

    across _.X + across _.Z

let tests =
    testList
        "AthleteShape"
        [ testCase "loose hair streams behind a runner, hangs on a standing man, and starts afresh after a seek"
          <| fun _ ->
              let rig = character.Value.Rig
              let joints = character.Value.JointCount
              let palettes = Array.create (SceneRoot.paletteSlots * joints) Matrix4x4.Identity
              let hair = HairSwing.Hair rig
              let speed = 7.0f

              // Slot 0 runs the way he faces (+z on the unposed body); slot 1 stands.
              let advance seconds along =
                  let roots = Array.create SceneRoot.count Matrix4x4.Identity
                  roots[0] <- Matrix4x4.CreateTranslation(0.0f, 0.0f, along)
                  hair.Advance(roots, palettes, joints, seconds)

              for frame in 0..180 do
                  let seconds = float frame / 60.0
                  advance seconds (speed * float32 seconds)

              let running = hair.Offsets[0]
              Expect.isLessThan running.Z -0.04f "the runner's hair trails him"
              Expect.isLessThan (Vector3(running.X, running.Y, running.Z).Length()) 0.121f "and stays on his head"
              Expect.isLessThan (hair.Offsets[1].Length()) 1e-3f "the standing man's hangs"

              let held = hair.Offsets[0]
              advance 3.0 (speed * 3.0f)
              Expect.equal hair.Offsets[0] held "a paused match does not move it"

              for frame in 1..240 do
                  advance (3.0 + float frame / 60.0) (speed * 3.0f)
                  Expect.isLessThan hair.Offsets[0].Z 0.0161f "it never swings into the neck"

              Expect.isLessThan (hair.Offsets[0].Length()) 5e-3f "it settles after he stops"

              advance 7.1 (speed * 3.0f + 0.7f)
              Expect.isGreaterThan (hair.Offsets[0].Length()) 0.01f "a start moves it again"
              advance 60.0 40.0f
              Expect.equal hair.Offsets[0] Vector4.Zero "a seek starts from rest"

          testCase "the pack lets a ponytail swing and keeps cropped hair still"
          <| fun _ ->
              let swing node =
                  let first, count = vertexRange node

                  Array.sub character.Value.Batches[0].Vertices first count
                  |> Array.map _.Color.Z
                  |> Array.max

              Expect.isGreaterThan (swing "FE Hair ponytail") 0.9f "the tip of the tail is free"
              Expect.isGreaterThan (swing "FE Hair medium") 0.1f "long hair gives a little"
              Expect.equal (swing "FE Hair short") 0.0f "a crop does not move"

          testCase "a body holds the litres its weight calls for, whatever the player's own proportions"
          <| fun _ ->
              // The pack states what the base body holds and what each side of an axis adds; the drawn skin is cut away
              // under the kit, so its own volume says nothing. build_shapes.py holds those numbers to the full mesh.
              use document =
                  JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, "player-motion.json")))

              let pack = document.RootElement.GetProperty("shapes")
              let stated (name: string) = pack.GetProperty(name).GetDouble()

              let axes =
                  pack.GetProperty("axes").EnumerateArray()
                  |> Seq.map (fun axis ->
                      let side (name: string) =
                          axis.GetProperty(name).GetProperty("litres").GetDouble()

                      side "minus", side "plus")
                  |> Seq.toArray

              let litres id body =
                  Array.fold2
                      (fun total weight (minus, plus) ->
                          total + abs (float weight) * (if weight > 0.0f then plus else minus))
                      (stated "litres")
                      (AthleteShape.weights character.Value.Shapes (PlayerId id) body)
                      axes

              for body in
                  [ average
                    physique 193 86 14 29
                    physique 168 62 7 23
                    physique 188 90 19 28
                    physique 184 72 8 19
                    physique 174 78 15 34 ] do
                  let wanted = float (AthleteShape.referenceMass body) / stated "density"
                  let drawn = [ for id in 1..30 -> litres id body ]

                  Expect.isLessThan
                      (abs (drawn.Head - wanted) / wanted)
                      0.04
                      $"{body.HeightCm} cm, {body.WeightKg} kg: {drawn.Head:F1} litres for {wanted:F1}"

                  Expect.isLessThan
                      ((List.max drawn - List.min drawn) / wanted)
                      0.001
                      "long arms or broad shoulders are paid for in flesh, never added to the scales"

          testCase "weight and strength shape the body: heavier is thicker, stronger is leaner"
          <| fun _ ->
              let light = waist (build 1 (physique 180 66 12 26))
              let heavy = waist (build 1 (physique 180 86 12 26))
              Expect.isGreaterThan heavy (light + 0.02f) "twenty kilograms show at the waist"

              let wiry = waist (build 1 (physique 180 78 6 26))
              let strong = waist (build 1 (physique 180 78 18 26))
              Expect.isLessThan strong (wiry - 0.004f) "at the same weight the stronger man has less of it there"

          testCase "a head grows less than the body: a tall man's is smaller against his height"
          <| fun _ ->
              let head height =
                  let asset = character.Value

                  let weights =
                      AthleteShape.weights
                          asset.Shapes
                          (PlayerId 1)
                          (physique height (int (23.1 * float height * float height / 10000.0)) 12 26)

                  weights[asset.Shapes.HeadAxis]

              Expect.isGreaterThan (head 168) (head 180 + 0.2f) "a short man's head is large on his body"
              Expect.isLessThan (head 195) (head 180 - 0.2f) "a tall man's is small"

          testCase "a player is the same man every time and nobody else"
          <| fun _ ->
              Expect.equal
                  (positions (build 7 average))
                  (positions (build 7 average))
                  "the same id builds the same body"

              let faces =
                  [ for id in 1..40 -> AthleteShape.weights character.Value.Shapes (PlayerId id) average ]

              Expect.equal (List.distinct faces).Length 40 "forty players, forty faces"

              Expect.isTrue
                  (faces |> List.forall (Array.forall (fun weight -> abs weight < 1.6f)))
                  "no trait leaves the range the shapes were authored in"

          testCase "legs, hips and boots stay where the motion and the contacts were authored"
          <| fun _ ->
              let asset = character.Value
              let body = build 11 (physique 191 95 18 31)

              for limb in [ asset.Rig.LeftLeg; asset.Rig.RightLeg ] do
                  for node in [ asset.Rig.Pelvis; limb.Upper; limb.Lower; limb.End ] do
                      Expect.isLessThan (body.Skeleton.Offsets[node].Length()) 1e-5f $"{asset.Rig.Names[node]} stays"

              Expect.isGreaterThan
                  (body.Skeleton.Offsets |> Array.map _.Length() |> Array.max)
                  0.002f
                  "his shoulders and arms are his own"

              let first, count = vertexRange "FE Boots"

              Expect.equal
                  (Array.sub (positions body) first count)
                  (Array.sub asset.Surface.Positions first count)
                  "the boots are nobody's but the pack's"

          testCase "in the bind pose a player's own skeleton leaves his own body untouched"
          <| fun _ ->
              // The inverse bind and the offsets are two halves of one statement; if they disagree the arms tear off.
              let rig = character.Value.Rig
              let skeleton = (build 12 (physique 188 92 18 27)).Skeleton
              let world = Array.create rig.Bind.Length Matrix4x4.Identity

              for node = 0 to rig.Bind.Length - 1 do
                  let bind = rig.Bind[node]

                  let local =
                      Matrix4x4.CreateScale bind.Scale
                      * Matrix4x4.CreateFromQuaternion bind.Rotation
                      * Matrix4x4.CreateTranslation(bind.Translation + skeleton.Offsets[node])

                  world[node] <-
                      if rig.Parents[node] < 0 then
                          local
                      else
                          local * world[rig.Parents[node]]

              for joint = 0 to rig.JointNodes.Length - 1 do
                  let skinning = skeleton.InverseBind[joint] * world[rig.JointNodes[joint]]

                  for probe in [ Vector3.Zero; Vector3(0.3f, 1.4f, 0.1f) ] do
                      Expect.isLessThan
                          (Vector3.Distance(Vector3.Transform(probe, skinning), probe))
                          1e-3f
                          rig.Names[rig.JointNodes[joint]]

          testCase "the shirt stays outside the body it is worn on"
          <| fun _ ->
              let asset = character.Value
              let skinFirst, skinCount = skin.Value
              let shirtFirst, shirtCount = shirt.Value
              let rest = asset.Surface
              let drawn = asset.Batches[0].Vertices

              /// The joint that moves a vertex most: which limb it belongs to.
              let joint vertex =
                  let j, w = drawn[vertex].Joints, drawn[vertex].Weights
                  [ w.X, j.X; w.Y, j.Y; w.Z, j.Z; w.W, j.W ] |> List.max |> snd

              let cloths =
                  [| shirtFirst .. shirtFirst + shirtCount - 1 |]
                  |> Array.groupBy joint
                  |> Map.ofArray

              // Every drawn point of skin the resting shirt covers, with the cloth of the same limb right above it that
              // faces the same way. Without those two the pair is often the lining, or the flank across the armpit.
              let covered =
                  [ for s in skinFirst .. skinFirst + skinCount - 1 do
                        match Map.tryFind (joint s) cloths with
                        | Some near ->
                            let apart c =
                                Vector3.DistanceSquared(rest.Positions[c], rest.Positions[s])
                                + 0.0025f * Vector3.DistanceSquared(rest.Normals[c], rest.Normals[s])

                            let cloth = near |> Array.minBy apart
                            let gap = rest.Positions[cloth] - rest.Positions[s]
                            let height = Vector3.Dot(gap, rest.Normals[s])

                            if
                                height > 0.003f
                                && height < 0.03f
                                && Vector3.Dot(rest.Normals[cloth], rest.Normals[s]) > 0.5f
                                && (gap - rest.Normals[s] * height).Length() < 0.01f
                            then
                                s, cloth
                        | None -> () ]

              Expect.isGreaterThan covered.Length 50 "the shoulders and neck lie under the shirt"

              for id, body in
                  [ 21, physique 174 82 16 34
                    22, physique 188 96 19 28
                    23, physique 184 66 6 18 ] do
                  let worn = positions (build id body)

                  let through =
                      covered
                      |> List.map (fun (s, c) -> Vector3.Dot(worn[c] - worn[s], rest.Normals[s]))
                      |> List.filter (fun height -> height <= 0.0f)

                  Expect.isEmpty
                      through
                      $"{body.HeightCm} cm, {body.WeightKg} kg: no skin comes through; {through.Length} of {covered.Length} do, worst {through |> List.fold min 0.0f}"

          testCase "in every authored movement, what a garment covers stays within what the renderer can put behind it"
          <| fun _ ->
              // The pack marks what each garment covers and the shader draws that much further away, so the cloth wins the
              // pixel. That only holds while no pose brings skin, or the shorts under the shirt, out past it by more.
              let asset = character.Value
              let drawn = asset.Batches[0].Vertices
              let world = CharacterPose.createScratch asset
              let palette = Array.create asset.JointCount Matrix4x4.Identity

              let skinned (places: Vector3[]) vertex =
                  let v = drawn[vertex]

                  let turn, place =
                      [ v.Weights.X, v.Joints.X
                        v.Weights.Y, v.Joints.Y
                        v.Weights.Z, v.Joints.Z
                        v.Weights.W, v.Joints.W ]
                      |> List.fold
                          (fun (turn, place) (weight, joint) ->
                              let bone = palette[int joint]

                              turn + weight * Vector3.TransformNormal(asset.Surface.Normals[vertex], bone),
                              place + weight * Vector3.Transform(places[vertex], bone))
                          (Vector3.Zero, Vector3.Zero)

                  place, Vector3.Normalize turn

              let range (first, count) = [| first .. first + count - 1 |]
              let isTucked vertex = drawn[vertex].Color.X > 0.99f

              let tuckedOf node =
                  range (vertexRange node) |> Array.filter isTucked

              /// The shorts' lining and waistband edge face the body, where no camera sees them.
              let facesOut vertex =
                  let place = asset.Surface.Positions[vertex]
                  Vector3.Dot(Vector3.Normalize(Vector3(place.X, 0.0f, place.Z)), asset.Surface.Normals[vertex]) > 0.5f

              /// A sleeve covers the arm and never the ribs it swings past, so each is measured against its own.
              let onArm vertex =
                  let v = drawn[vertex]

                  let joint =
                      [ v.Weights.X, v.Joints.X; v.Weights.Y, v.Joints.Y; v.Weights.Z, v.Joints.Z ]
                      |> List.maxBy fst
                      |> snd

                  let name = asset.Rig.Names[asset.Rig.JointNodes[int joint]]

                  name.StartsWith "upper_arm"
                  || name.StartsWith "elbow"
                  || name.StartsWith "forearm"

              let tucks vertex = drawn[vertex].Color.X

              let layers =
                  [ "skin", tucks, tuckedOf "FE Skin", [| "FE Jersey"; "FE Shorts"; "FE Socks"; "FE Boots" |]
                    "arms under long sleeves",
                    (fun vertex -> drawn[vertex].Color.Y),
                    range (vertexRange "FE Skin")
                    |> Array.filter (fun s -> drawn[s].Color.Y > 0.99f),
                    [| "FE Jersey"; "FE Sleeve long" |]
                    "shorts",
                    tucks,
                    range (vertexRange "FE Shorts")
                    |> Array.filter (fun s -> drawn[s].Color.X > 0.02f && facesOut s),
                    [| "FE Jersey" |] ]
                  |> List.map (fun (name, cover: int -> float32, tucked, garments) ->
                      let cloth = garments |> Array.collect (vertexRange >> range)
                      Expect.isGreaterThan tucked.Length 150 $"the kit covers a good part of the {name}"
                      name, cover, tucked, Array.map onArm tucked, cloth, Array.map onArm cloth)

              // How far each covered point stands out past the nearest cloth that faces within 60 degrees of its way: the
              // lining faces it, and the cloth under a sleeve faces the ground beside the flank.
              let past places (cover: int -> float32) (tucked: int[]) (tuckedOnArm: bool[]) cloth (clothOnArm: bool[]) =
                  let worn = cloth |> Array.Parallel.map (skinned places)

                  tucked
                  |> Array.Parallel.mapi (fun row s ->
                      let at, normal = skinned places s
                      let mutable nearest = Single.MaxValue
                      let mutable height = 0.0f

                      for index = 0 to worn.Length - 1 do
                          let place, outward = worn[index]
                          let distance = Vector3.DistanceSquared(place, at)

                          if
                              distance < nearest
                              && clothOnArm[index] = tuckedOnArm[row]
                              && Vector3.Dot(outward, normal) > 0.5f
                          then
                              nearest <- distance
                              height <- Vector3.Dot(at - place, outward)

                      // The mark fades in from the hem, and with it how far the renderer moves the point back.
                      height - cover s * AthleteMaterial.tuckDepth)

              let bodies =
                  [ "the base body", asset.Surface.Positions
                    "a strong 96 kg", positions (build 22 (physique 188 96 19 28))
                    "a slight 66 kg", positions (build 23 (physique 184 66 6 18)) ]

              for KeyValue(name, clip) in asset.Clips do
                  for step in 0..3 do
                      CharacterPose.sampleInto asset clip (clip.Duration * float step / 4.0) world palette 0

                      for body, places in bodies do
                          for layer, cover, tucked, tuckedOnArm, cloth, clothOnArm in layers do
                              Expect.isLessThan
                                  (past places cover tucked tuckedOnArm cloth clothOnArm |> Array.max)
                                  0.0f
                                  $"{body}, {name} at {step} quarters: metres of {layer} left in front of the cloth over it"

          testCase "packed normals come back within a twentieth of a degree"
          <| fun _ ->
              let unpack (packed: uint32) =
                  let part shift =
                      max -1.0f (float32 (int16 (packed >>> shift)) / 32767.0f)

                  let x, y = part 0, part 16
                  let z = 1.0f - abs x - abs y
                  let fold = max -z 0.0f

                  Vector3.Normalize(
                      Vector3((if x >= 0.0f then x - fold else x + fold), (if y >= 0.0f then y - fold else y + fold), z)
                  )

              for i in 0..199 do
                  let z = 1.0f - 2.0f * (float32 i + 0.5f) / 200.0f
                  let around = 2.399963f * float32 i
                  let r = MathF.Sqrt(1.0f - z * z)
                  let normal = Vector3(r * MathF.Cos around, r * MathF.Sin around, z)

                  Expect.isGreaterThan
                      (Vector3.Dot(normal, unpack (AthleteShape.packNormal normal)))
                      0.9999996f
                      $"{normal}"

          testCase
              "3D anatomical sculpting gives footballers fuller quads, diamond calves, athletic arms and tailored shorts"
          <| fun _ ->
              let asset = character.Value
              let basePos = asset.Surface.Positions
              let striker = positions (build 101 (physique 188 90 19 28))
              let winger = positions (build 102 (physique 168 62 7 23))

              let skinFirst, skinCount = skin.Value
              let shortsFirst, shortsCount = vertexRange "FE Shorts"

              let selectOnBase verts y0 y1 xMin =
                  verts
                  |> Array.filter (fun v ->
                      let p = basePos[v]
                      p.Y >= y0 && p.Y <= y1 && p.X >= xMin)

              let meanX indices (pos: Vector3[]) =
                  indices |> Array.averageBy (fun v -> pos[v].X)

              let skinVerts = [| skinFirst .. skinFirst + skinCount - 1 |]
              let shortsVerts = [| shortsFirst .. shortsFirst + shortsCount - 1 |]

              // Sculpted outer quad sweep (vastus lateralis) expands on a powerful striker compared to un-sculpted base.
              let quadIndices = selectOnBase skinVerts 0.68f 0.78f 0.13f

              Expect.isGreaterThan
                  (meanX quadIndices striker)
                  (meanX quadIndices basePos + 0.004f)
                  "powerful striker has fuller outer quadriceps"

              // Tailored shorts reduce lateral ballooning at the hem compared to the un-sculpted MakeHuman shape alone.
              let wingerWeights =
                  AthleteShape.weights asset.Shapes (PlayerId 102) (physique 168 62 7 23)

              let wingerRaw = AthleteShape.positions asset.Shapes asset.Surface wingerWeights
              let hemIndices = selectOnBase shortsVerts 0.64f 0.72f 0.16f

              Expect.isLessThan
                  (meanX hemIndices winger)
                  (meanX hemIndices wingerRaw - 0.004f)
                  "shorts drape closer to the thigh instead of flaring like a box"

          testCase "garments stay outside the sculpted body on all six body archetypes"
          <| fun _ ->
              let asset = character.Value
              let links = asset.Surface.Anatomy.ClearanceLinks

              let archetypes =
                  [ "small-winger", physique 168 62 7 23
                    "thin-teenager", physique 184 68 8 19
                    "midfielder", physique 179 75 12 26
                    "stocky-veteran", physique 174 80 15 35
                    "powerful-striker", physique 188 90 19 28
                    "keeper", physique 193 86 14 29 ]

              for index, (label, p) in List.indexed archetypes do
                  let id = PlayerId(300 + index)

                  let raw =
                      AthleteShape.positions asset.Shapes asset.Surface (AthleteShape.weights asset.Shapes id p)

                  let worn = positions (build (300 + index) p)

                  let breaches =
                      links
                      |> Array.choose (fun link ->
                          let gap =
                              Vector3.Dot(worn[link.GarmentVertex] - worn[link.SkinVertex], link.SkinNormal)

                          if gap < 0.001f then Some(link.Layer, gap) else None)

                  Expect.isEmpty breaches $"{label}: outer garment shell breached by skin ({breaches.Length} vertices)"

                  let maxGarmentDelta =
                      [| 0 .. worn.Length - 1 |]
                      |> Array.choose (fun v ->
                          match asset.Surface.Anatomy.Layers[v] with
                          | MeshLayer.JerseyLayer
                          | MeshLayer.ShortsLayer
                          | MeshLayer.SocksLayer
                          | MeshLayer.LongSleeveLayer -> Some(Vector3.Distance(worn[v], raw[v]))
                          | _ -> None)
                      |> Array.max

                  Expect.isLessThan
                      maxGarmentDelta
                      0.025f
                      $"{label}: no garment vertex jumps wildly from cross-limb clearance (max {maxGarmentDelta:F4} m)"

                  // Verify solidified shorts walls never invert (inner lining must stay behind outer shell).
                  let shortsVerts =
                      [| for v = 0 to asset.Surface.Anatomy.Layers.Length - 1 do
                             if asset.Surface.Anatomy.Layers[v] = MeshLayer.ShortsLayer then
                                 yield v |]

                  let invertedPairs =
                      shortsVerts
                      |> Array.choose (fun v ->
                          let bp = asset.Surface.Positions[v]
                          let bn = asset.Surface.Normals[v]

                          if bp.Y < 0.85f && bp.Z < -0.02f && bn.Z < -0.2f then
                              let mutable best = -1
                              let mutable bestD = 0.004f

                              for u in shortsVerts do
                                  if u <> v && Vector3.Dot(bn, asset.Surface.Normals[u]) < -0.4f then
                                      let d = Vector3.Distance(bp, asset.Surface.Positions[u])

                                      if d < bestD then
                                          bestD <- d
                                          best <- u

                              if best >= 0 then
                                  let gap = Vector3.Dot(worn[v] - worn[best], bn)
                                  if gap < 0.0002f then Some(v, best, gap) else None
                              else
                                  None
                          else
                              None)

                  Expect.isEmpty
                      invertedPairs
                      $"{label}: solidified shorts inner lining stayed behind outer shell ({invertedPairs.Length} inverted)" ]
