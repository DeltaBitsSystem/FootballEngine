module FootballEngine.Client.Tests.StadiumDetailTests

open System
open System.IO
open System.Numerics
open Expecto
open FootballEngine.Client.Match3D

// What a close camera sees: seats, fascias and fittings must meet the concrete they are fixed to.

let private layouts =
    lazy
        [ for name, reputation, level, seed in
              [ "giant", 9600, 0, 7
                "big", 7800, 0, 11
                "closed", 5200, 0, 19
                "small", 3300, 0, 23 ] -> name, StadiumLayout.generate reputation level seed ]

let private distance (ax: float, ay: float) (bx: float, by: float) = Double.Hypot(bx - ax, by - ay)

let private along (x: float) (y: float) (yaw: float) (length: float) =
    let a = yaw * Math.PI / 180.0
    x + Math.Cos a * length, y + Math.Sin a * length

let private kit =
    lazy
        (match StadiumKit.load (Path.Combine(AppContext.BaseDirectory, "Assets", "MatchViewer", "StadiumKit")) with
         | Ok loaded -> fst loaded
         | Error error -> failtest error)

/// Shipped vertices in piece space (z up, +y towards the pitch): position, normal, surface.
let private mesh (id: string) (lod: int) =
    let data = kit.Value

    match StadiumKit.pieceIndex data id with
    | None -> failtest $"kit has no {id}"
    | Some index ->
        let range = data.Pieces[index].Lods[lod].Opaque
        let turn (v: Vector3) = Vector3(v.X, -v.Z, v.Y)

        [| for at in range.First .. range.First + range.Count - 1u ->
               let vertex = data.Vertices[int data.Indices[int at]]
               turn vertex.Position, turn vertex.Normal, vertex.Surface |]

let tests =
    testList
        "FootballEngine.Client.Match3D stadium detail"
        [ testCase "corner rows keep the seat pitch however far back they are" (fun _ ->
              for name, layout in layouts.Value do
                  for stand in
                      layout.Stands
                      |> List.filter (fun s -> s.Kind = StadiumLayout.Corner && s.Seated) do
                      for ti, tier in List.indexed stand.Tiers do
                          let seats = StadiumLayout.seatPositions stand tier

                          for row, members in seats |> Array.groupBy (fun (_, _, _, _, row) -> row) do
                              let gaps =
                                  members
                                  |> Array.map (fun (x, y, _, _, _) -> x, y)
                                  |> Array.pairwise
                                  |> Array.map (fun (a, b) -> distance a b)
                                  |> Array.sort

                              if gaps.Length > 0 then
                                  let label = $"{name} {stand.Side} tier {ti} row {row}"
                                  Expect.isGreaterThan gaps[0] 0.45 $"{label}: seats overlap"
                                  // A row shares out less than one seat of slack, a few centimetres each; fanning was many times that.
                                  Expect.isLessThan gaps[gaps.Length / 2] 0.56 $"{label}: seats fan out")
          testCase "no straight run ends in a strip of two or three seats" (fun _ ->
              for name, layout in layouts.Value do
                  for stand in
                      layout.Stands
                      |> List.filter (fun s -> s.Kind = StadiumLayout.Straight && s.Seated) do
                      let first =
                          StadiumLayout.seatPositions stand stand.Tiers.Head
                          |> Array.filter (fun (_, _, _, _, row) -> row = 0)
                          |> Array.map (fun (x, y, _, _, _) -> x, y)

                      let mutable block = 1

                      for a, b in Array.pairwise first do
                          if distance a b > 0.9 then
                              Expect.isGreaterThanOrEqual block 6 $"{name} {stand.Side}"
                              block <- 1
                          else
                              block <- block + 1

                      Expect.isGreaterThanOrEqual block 6 $"{name} {stand.Side} last block")
          testCase "no seat stands inside a vomitory" (fun _ ->
              for name, layout in layouts.Value do
                  let seats =
                      [| for stand in layout.Stands do
                             for tier in stand.Tiers do
                                 yield! StadiumLayout.seatPositions stand tier |]

                  for portal in layout.Pieces |> List.filter (fun p -> p.Piece = "vomitory") do
                      let a = portal.Yaw * Math.PI / 180.0

                      for x, y, z, _, _ in seats do
                          let dx, dy = x - portal.X, y - portal.Y
                          let side = dx * Math.Cos a + dy * Math.Sin a
                          let out = dy * Math.Cos a - dx * Math.Sin a
                          // The case is 3 m wide and 4 m deep; a seat is 0.44 m wide.
                          let inside =
                              abs side < 1.5 + 0.2 && out < -0.1 && out > -3.9 && abs (z - portal.Z) < 3.5

                          if inside then
                              failtest $"{name}: seat {x}, {y}, {z} is inside the portal at {portal.X}, {portal.Y}")
          testCase "corner fascia modules start and end on the concrete's own vertices" (fun _ ->
              for name, layout in layouts.Value |> List.filter (fun (_, l) -> l.Shape = StadiumLayout.Bowl) do
                  let ribbons = layout.Pieces |> List.filter (fun p -> p.Piece = "led_ribbon")

                  for stand in layout.Stands |> List.filter (fun s -> s.Kind = StadiumLayout.Corner) do
                      for tier in stand.Tiers.Tail do
                          let joints =
                              StadiumLayout.frontFrames stand 2.0
                              |> Array.map (fun ((x, y), (nx, ny)) ->
                                  x + nx * (tier.FrontOffset - 0.04), y + ny * (tier.FrontOffset - 0.04))

                          for start, finish in Array.pairwise joints do
                              let covered =
                                  ribbons
                                  |> List.exists (fun p ->
                                      let sx, _, _ = p.Scale

                                      abs (p.Z - (tier.BaseHeight - 1.35)) < 0.002
                                      && distance (p.X, p.Y) start < 0.005
                                      && distance (along p.X p.Y p.Yaw (10.0 * sx)) finish < 0.01)

                              Expect.isTrue covered $"{name} {stand.Side}: the wall shows through at {start}")
          testCase "railings and roof light bars meet end to end around a bowl" (fun _ ->
              for name, layout in layouts.Value |> List.filter (fun (_, l) -> l.Shape = StadiumLayout.Bowl) do
                  for length, pieces in [ 2.0, [ "railing"; "railing_glass" ]; 10.0, [ "roof_light_bar" ] ] do
                      let placed = layout.Pieces |> List.filter (fun p -> List.contains p.Piece pieces)

                      for p in placed do
                          let sx, _, _ = p.Scale
                          let finish = along p.X p.Y p.Yaw (length * sx)

                          let joined =
                              placed
                              |> List.exists (fun next ->
                                  abs (next.Z - p.Z) < 0.002 && distance finish (next.X, next.Y) < 0.02)

                          Expect.isTrue joined $"{name}: {p.Piece} at {p.X}, {p.Y} has a gap after it")
          testCase "a scoreboard under a roof hangs in view, inside the roof's front edge" (fun _ ->
              for name, layout in layouts.Value do
                  for board in layout.Pieces |> List.filter (fun p -> p.Piece = "scoreboard") do
                      let side = if board.X < 0.0 then "west" else "east"
                      let stand = layout.Stands |> List.find (fun s -> s.Side = side)

                      if stand.Roof <> StadiumLayout.NoRoof then
                          let top = List.last stand.Tiers
                          let root = top.BackOffset + 0.6
                          let offset = abs board.X - abs (fst stand.Start)
                          let span = StadiumLayout.roofSpan stand.Roof
                          Expect.isLessThan offset (root - span + 2.0) $"{name}: hidden behind the roof's front edge"

                          Expect.isLessThan
                              (board.Z + 7.3)
                              (top.TopHeight + StadiumLayout.roofClearance)
                              $"{name}: through the roof")
          testCase "cabinets lean back, so their screens face up from the pitch" (fun _ ->
              for lod in 0..2 do
                  let screen =
                      mesh "adboard" lod
                      |> Array.filter (fun (_, _, surface) -> surface = uint32 StadiumSurface.KitLed)

                  Expect.isNonEmpty screen $"LOD{lod} has a screen"

                  for _, stored, _ in screen do
                      // The quad is wound away from the pitch; the shader lights whichever side faces the lens.
                      let normal = if stored.Y < 0.0f then -stored else stored
                      Expect.isGreaterThan normal.Y 0.95f $"LOD{lod}: towards the pitch"
                      Expect.isGreaterThan normal.Z 0.15f $"LOD{lod}: leaning over the pitch")
          testCase "no front face of a fascia lies in the plane of the concrete it is fixed to" (fun _ ->
              let layout = snd layouts.Value.Head
              let ribbons = layout.Pieces |> List.filter (fun p -> p.Piece = "led_ribbon")

              for stand in layout.Stands |> List.filter (fun s -> s.Kind = StadiumLayout.Straight) do
                  let (frontX, frontY), (nx, ny) = (StadiumLayout.frontFrames stand 10.0)[0]

                  for tier in stand.Tiers.Tail do
                      let out (p: StadiumLayout.Piece) =
                          (p.X - frontX) * nx + (p.Y - frontY) * ny

                      let module' =
                          ribbons
                          |> List.find (fun p ->
                              abs (out p - tier.FrontOffset) < 0.2
                              && abs (p.Z - (tier.BaseHeight - 1.35)) < 0.002)

                      // Piece +y is the pitch side, against the stand's outward normal.
                      let wallInPiece = float32 (out module' - tier.FrontOffset)

                      for lod in 0..2 do
                          for position, normal, _ in mesh "led_ribbon" lod do
                              if normal.Y > 0.9f then
                                  Expect.isGreaterThan position.Y (wallInPiece + 0.01f) $"LOD{lod} sits in the wall")
          testCase "the fascia's screen covers its face and carries the bezel past the artwork" (fun _ ->
              let data = kit.Value
              let index = (StadiumKit.pieceIndex data "led_ribbon").Value

              for lod in 0..2 do
                  let range = data.Pieces[index].Lods[lod].Opaque

                  let screen =
                      [| for at in range.First .. range.First + range.Count - 1u ->
                             data.Vertices[int data.Indices[int at]] |]
                      |> Array.filter (fun v -> v.Surface = uint32 StadiumSurface.KitLed)

                  let low, high =
                      screen |> Array.minBy _.Position.Y, screen |> Array.maxBy _.Position.Y

                  Expect.floatClose Accuracy.low (float (high.Position.Y - low.Position.Y)) 0.8 $"LOD{lod}: whole face"
                  let v = screen |> Array.map _.Uv.Y
                  Expect.isLessThan (Array.min v) -0.02f $"LOD{lod}: no bezel on one edge"
                  Expect.isGreaterThan (Array.max v) 1.02f $"LOD{lod}: no bezel on the other edge")
          testCase "authored board pieces lose triangles at every level and weld no edge of four faces" (fun _ ->
              for id in [ "adboard"; "led_ribbon"; "scoreboard"; "vomitory" ] do
                  let levels = [| for lod in 0..2 -> mesh id lod |]
                  Expect.isGreaterThan levels[0].Length levels[1].Length $"{id}: LOD1 costs as much as LOD0"
                  Expect.isGreaterThan levels[1].Length levels[2].Length $"{id}: LOD2 costs as much as LOD1"

                  for lod, vertices in Array.indexed levels do
                      let key (p: Vector3) =
                          let at (value: float32) = int (round (float value * 10000.0))
                          at p.X, at p.Y, at p.Z

                      let shared =
                          [| for first in 0..3 .. vertices.Length - 1 do
                                 let corner k =
                                     let position, _, _ = vertices[first + k % 3]
                                     key position

                                 for k in 0..2 -> min (corner k) (corner (k + 1)), max (corner k) (corner (k + 1)) |]
                          |> Array.countBy (fun edge -> edge)
                          |> Array.filter (fun (_, faces) -> faces > 2)

                      Expect.isEmpty shared $"{id} LOD{lod}: boxes welded along an edge")
          testCase "the shader draws the bezel as high as the kit authors it" (fun _ ->
              let shader =
                  ViewerShaders.source "StadiumScene"
                  |> Option.defaultWith (fun () -> failtest "StadiumScene")

              let found =
                  Text.RegularExpressions.Regex.Match(shader, @"LED_FASCIA_BEZEL: f32 = ([0-9.]+);")

              Expect.isTrue found.Success "the shader names the bezel"
              let data = kit.Value
              let index = (StadiumKit.pieceIndex data "led_ribbon").Value
              let range = data.Pieces[index].Lods[0].Opaque

              let screen =
                  [| for at in range.First .. range.First + range.Count - 1u -> data.Vertices[int data.Indices[int at]] |]
                  |> Array.filter (fun v -> v.Surface = uint32 StadiumSurface.KitLed)

              let over = -(screen |> Array.map _.Uv.Y |> Array.min)

              let drawn =
                  float (Single.Parse(found.Groups[1].Value, Globalization.CultureInfo.InvariantCulture))

              Expect.floatClose Accuracy.low (float over * 0.75) drawn "bezel metres")
          testCase "a seated ground's capacity is the seats it draws" (fun _ ->
              for name, layout in layouts.Value do
                  if layout.Stands |> List.forall _.Seated then
                      let drawn =
                          layout.Stands
                          |> List.sumBy (fun stand ->
                              stand.Tiers
                              |> List.sumBy (fun tier -> (StadiumLayout.seatPositions stand tier).Length))

                      Expect.equal layout.Capacity drawn name)
          testCase "the scoreboard's beam meets the truss's bottom chord and its case stays clear" (fun _ ->
              let mutable checkedBoards = 0

              for name, layout in layouts.Value do
                  for board in layout.Pieces |> List.filter (fun p -> p.Piece = "scoreboard") do
                      let stand =
                          layout.Stands
                          |> List.find (fun s -> s.Side = (if board.X < 0.0 then "west" else "east"))

                      if stand.Roof <> StadiumLayout.NoRoof then
                          checkedBoards <- checkedBoards + 1

                          let carrying =
                              layout.Pieces
                              |> List.exists (fun p ->
                                  p.Piece.StartsWith "roof_truss"
                                  && abs (p.Y - board.Y) < 8.0
                                  && sign p.X = sign board.X
                                  && abs p.X > abs board.X)

                          Expect.isTrue carrying $"{name}: no truss crosses the beam"
                          let top = List.last stand.Tiers
                          let span = StadiumLayout.roofSpan stand.Roof
                          let truss = mesh ("roof_" + StadiumLayout.roofName stand.Roof) 0

                          let lowestNear (y: float32) =
                              truss
                              |> Array.choose (fun (p, _, _) ->
                                  if abs (p.Y - y) < 0.3f && abs p.X < 0.4f then
                                      Some(float p.Z)
                                  else
                                      None)
                              |> Array.min

                          // The chord is one straight tube, so its two ends give it everywhere between.
                          let root, tip = lowestNear 0.0f, lowestNear (float32 span)
                          let front = top.BackOffset + 0.6 - (abs board.X - abs (fst stand.Start))

                          let chordAt back =
                              top.TopHeight
                              + StadiumLayout.roofClearance
                              + root
                              + (tip - root) * (front - back) / span

                          let case = mesh "scoreboard" 0 |> Array.map (fun (p, _, _) -> p)
                          let beam = board.Z + float (case |> Array.map _.Z |> Array.max)
                          let gap = chordAt 0.61 - beam
                          Expect.isGreaterThan gap -0.06 $"{name}: the beam is in the chord"
                          Expect.isLessThan gap 0.1 $"{name}: the board hangs from nothing"

                          for point in case do
                              if point.Z <= 7.31f then
                                  Expect.isGreaterThan
                                      (chordAt (float -point.Y))
                                      (board.Z + float point.Z + 0.1)
                                      $"{name}: the truss runs through the case"

              Expect.isGreaterThan checkedBoards 0 "some ground hangs one")
          testCase "a gangway leads from every vomitory's mouth towards the aisles" (fun _ ->
              for name, layout in layouts.Value do
                  let seats =
                      [| for stand in layout.Stands do
                             for tier in stand.Tiers do
                                 yield! StadiumLayout.seatPositions stand tier |]

                  for portal in layout.Pieces |> List.filter (fun p -> p.Piece = "vomitory") do
                      let a = portal.Yaw * Math.PI / 180.0

                      for x, y, z, _, _ in seats do
                          let dx, dy = x - portal.X, y - portal.Y
                          let side = dx * Math.Cos a + dy * Math.Sin a
                          let out = dy * Math.Cos a - dx * Math.Sin a

                          if abs side < 3.0 && out > 0.0 && out < 0.75 && abs (z - portal.Z) < 1.2 then
                              failtest $"{name}: seat {x}, {y}, {z} shuts the portal at {portal.X}, {portal.Y} in")
          testCase "corner blocks keep a straight aisle edge instead of stepping as rows gain seats" (fun _ ->
              for name, layout in layouts.Value do
                  for stand in
                      layout.Stands
                      |> List.filter (fun s -> s.Kind = StadiumLayout.Corner && s.Seated) do
                      let cx, cy = stand.Centre

                      for tier in stand.Tiers do
                          for last in [ false; true ] do
                              let edges =
                                  StadiumLayout.seatPositions stand tier
                                  |> Array.groupBy (fun (_, _, _, _, row) -> row)
                                  |> Array.map (fun (_, members) ->
                                      let x, y, _, _, _ = if last then Array.last members else members[0]
                                      let edge = if last then stand.A1 else stand.A0
                                      let angle = Math.Atan2(y - cy, x - cx) - edge * Math.PI / 180.0
                                      Math.IEEERemainder(angle, 2.0 * Math.PI) * distance (x, y) (cx, cy))

                              if edges.Length > 0 then
                                  Expect.isLessThan (Array.max edges - Array.min edges) 0.04 $"{name} {stand.Side}") ]
