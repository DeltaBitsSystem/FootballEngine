module FootballEngine.Client.Tests.BoardsTests

open System
open System.IO
open System.Numerics
open Expecto
open Fenix.Core
open FootballEngine.Client.Match3D

let private asset (parts: string list) =
    Path.Combine(Array.ofList (AppContext.BaseDirectory :: "Assets" :: parts))

let private shipped =
    lazy
        (match BoardConfig.load (asset [ "MatchViewer"; "Boards"; "boards.json" ]) with
         | Ok config -> config
         | Error error -> failtest error)

let private typefaces =
    lazy
        (for name in [ "BarlowCondensed-ExtraBold.ttf"; "BarlowCondensed-SemiBold.ttf" ] do
            if not (File.Exists(asset [ "Fonts"; name ])) then
                failtest $"missing font {name}"

         ({ Wordmark = "Barlow Condensed"
            Label = "Barlow Condensed" }
         : BoardTypefaces))

let private fixture: BoardFixture =
    { Home = "Home Town"
      Away = "Away City"
      Competition = None
      HomePrimary = Vector3(0.75f, 0.03f, 0.03f)
      HomeSecondary = Vector3.One
      AwayPrimary = 0x1457A6u
      Kits = ValueNone }

let private segment (left: Vector3) (right: Vector3) =
    { Left = left
      Right = right
      Length = Vector3.Distance(left, right) }

let private linear (value: byte) =
    let v = float value / 255.0

    if v <= 0.04045 then
        v / 12.92
    else
        ((v + 0.055) / 1.055) ** 2.4

let private depthTests =
    testList
        "reversed depth"
        [ testCase "depth falls with distance and separates a recessed screen at 200 m" (fun _ ->
              let frame = ViewerCamera.frame ViewerCamera.Broadcast 1.6f [] Vector3.Zero
              let matrix = ViewerCamera.viewProjection 1.6f frame
              let forward = Vector3.Normalize(frame.Target - frame.Position)

              let depth (metres: float32) =
                  let clip =
                      Vector4.Transform(Vector4(frame.Position + forward * metres, 1.0f), matrix)

                  clip.Z / clip.W

              let depths =
                  [| 2.0f; 5.0f; 20.0f; 60.0f; 100.0f; 200.0f; 300.0f |] |> Array.map depth

              for near, far in Array.pairwise depths do
                  Expect.isGreaterThan near far "nearer is larger"

              Expect.isTrue (depths |> Array.forall (fun d -> d >= 0.0f && d <= 1.0f)) "inside the clip range"
              Expect.isGreaterThan (depth 200.0f) (depth 200.008f) "an 8 mm recess resolves at 200 m"
              // The matrix alone proves nothing: a fixed-point target or the usual clear and compare undo it.
              Expect.equal
                  Fenix.Engine.Render.WebGPU.ReversedDepth.format
                  Silk.NET.WebGPU.TextureFormat.Depth32float
                  "float depth"

              Expect.equal Fenix.Engine.Render.WebGPU.ReversedDepth.clear 0.0f "cleared to far"

              Expect.equal
                  Fenix.Engine.Render.WebGPU.ReversedDepth.nearer
                  Silk.NET.WebGPU.CompareFunction.Greater
                  "nearer is greater"

              let n, f = frame.NearPlane, frame.FarPlane

              for metres in [ 5.0f; 20.0f; 100.0f ] do
                  let recovered = n * f / (n + depth metres * (f - n))
                  Expect.isLessThan (abs (recovered - metres) / metres) 0.002f "the output pass's linearisation") ]

let private runTests =
    testList
        "runs"
        [ testCase "a bent run accumulates length whatever the input order" (fun _ ->
              let a, b, c, d =
                  Vector3(0.0f, 0.0f, 1.0f),
                  Vector3(3.0f, 4.0f, 1.0f),
                  Vector3(9.0f, 12.0f, 1.0f),
                  Vector3(9.0f, 14.0f, 1.0f)

              let placed = BoardRuns.place [| segment b c; segment c d; segment a b |]
              Expect.equal (placed |> Array.map _.Start) [| 5.0f; 15.0f; 0.0f |] "metres from the open end"
              Expect.equal (placed |> Array.map _.RunLength) [| 17.0f; 17.0f; 17.0f |] "one run")
          testCase "a gap wider than a joint starts another run" (fun _ ->
              let first = segment Vector3.Zero (Vector3(4.0f, 0.0f, 0.0f))
              let second = segment (Vector3(4.2f, 0.0f, 0.0f)) (Vector3(8.0f, 0.0f, 0.0f))
              let placed = BoardRuns.place [| first; second |]
              Expect.equal (placed |> Array.map _.Start) [| 0.0f; 0.0f |] "two runs"
              Expect.equal (placed |> Array.map _.RunLength) [| first.Length; second.Length |] "two lengths")
          testCase "a closed ring is cut once, at its first segment" (fun _ ->
              let p = [| Vector3.Zero; Vector3(4.0f, 0.0f, 0.0f); Vector3(4.0f, 3.0f, 0.0f) |]

              let placed =
                  BoardRuns.place [| segment p[1] p[2]; segment p[2] p[0]; segment p[0] p[1] |]

              Expect.equal (placed |> Array.map _.Start) [| 0.0f; 3.0f; 8.0f |] "one cut"
              Expect.equal (placed |> Array.map _.RunLength) [| 12.0f; 12.0f; 12.0f |] "the whole ring")
          testCase "a creative keeps the proportions of a screen of any height" (fun _ ->
              // Eight metres on the 0.9 m perimeter at one texel a diode; the shallower fascia shows it smaller.
              for height, metres in [ 0.9f, 8.0; 0.75f, 20.0 / 3.0 ] do
                  Expect.floatClose
                      Accuracy.medium
                      (float (BoardConfig.creativeLength height))
                      metres
                      $"{height} m screen")
          testCase "every run holds whole panels and none crops its creative's content" (fun _ ->
              for creative in [ BoardConfig.creativeLength 0.9f; BoardConfig.creativeLength 0.75f ] do
                  // The runs of generated grounds that were cut mid-word, and the shortest worth showing.
                  for run in [ 8.0f; 12.0f; 59.2f; 104.0f; 531.52f; 647.05f ] do
                      let panel = BoardRuns.panelLength run creative
                      let panels = float (run / panel)
                      Expect.isLessThan (abs (panels - Math.Round panels)) 1e-3 $"{run} m: cut at its end"
                      Expect.isGreaterThanOrEqual panel (0.97f * creative) $"{run} m: creative cropped"
                      Expect.isLessThan panel (2.0f * creative + 0.01f) $"{run} m: room for one more") ]

let private scored seconds home =
    { Seconds = seconds
      Home = home
      Withdrawn = Double.PositiveInfinity }

let private scheduleTests =
    testList
        "schedule"
        [ testCase "a slot holds, then slides to exactly the next slot's creative" (fun _ ->
              let config = shipped.Value
              let held = BoardSchedule.rotation config 0 1.0
              Expect.equal held.Progress 0.0f "holding"
              Expect.equal held.Current (BoardLayers.ofSlot config.Rotation[0]) "first slot"

              let middle =
                  BoardSchedule.rotation config 0 (config.SlotSeconds - config.SlideSeconds / 2.0)

              Expect.floatClose Accuracy.low (float middle.Progress) 0.5 "half way"
              Expect.equal middle.Next (BoardSchedule.rotation config 0 config.SlotSeconds).Current "lands on it")
          testCase "the rotation is periodic and the fascia runs ahead by its phase" (fun _ ->
              let config = shipped.Value
              let period = float config.Rotation.Length * config.SlotSeconds

              for second in [ 0.0; 31.0; 95.0; 1800.0 ] do
                  Expect.equal
                      (BoardSchedule.rotation config 0 (second + period))
                      (BoardSchedule.rotation config 0 second)
                      "period"

                  Expect.equal
                      (BoardSchedule.rotation config config.FasciaPhaseSlots second)
                      (BoardSchedule.rotation config 0 (second + float config.FasciaPhaseSlots * config.SlotSeconds))
                      "phase")
          testCase "a goal takes every channel over, then the rotation resumes where it paused" (fun _ ->
              let config = shipped.Value
              let goals = [ scored 100.0 false ]

              for phase in [ 0; config.FasciaPhaseSlots ] do
                  Expect.equal
                      (BoardSchedule.channel config phase goals 99.0)
                      (BoardSchedule.rotation config phase 99.0)
                      "before"

                  let during = BoardSchedule.channel config phase goals 105.0
                  Expect.equal during.Current (BoardLayers.goalAway config) "the scorer's creative"
                  Expect.equal during.Progress 0.0f "held"
                  let paused = config.GoalTakeoverSeconds + config.SlideSeconds

                  Expect.equal
                      (BoardSchedule.channel config phase goals (100.0 + paused + 3.0))
                      (BoardSchedule.rotation config phase 103.0)
                      "after")
          testCase "no goal timing cuts a screen: creatives only ever slide" (fun _ ->
              let config = shipped.Value
              let step = 0.02
              // Share of a panel that can change hands in one step while sliding, plus one sample of slack.
              let limit = step / config.SlideSeconds + 0.051

              let layerAt (state: BoardChannelState) (position: float32) =
                  if position >= 1.0f - state.Progress then
                      state.Next
                  else
                      state.Current

              let random = Random(7)

              let randomGoals () =
                  [ for _ in 1 .. random.Next(1, 5) ->
                        let at = random.NextDouble() * 75.0
                        let goal = scored at (random.Next 2 = 0)

                        if random.Next 3 = 0 then
                            { goal with
                                Withdrawn = at + random.NextDouble() * 18.0 }
                        else
                            goal ]

              let cases =
                  [ [ scored 15.7 true ] // its exit crosses a slot
                    [ scored 29.7 true ] // lands mid-slide
                    [ scored 40.0 true; scored 45.0 false ] // a second goal during a takeover
                    [ scored 40.0 true; scored 40.2 false ]
                    [ scored 40.0 true; scored 54.2 false ] // during the slide out
                    [ { scored 40.0 true with
                          Withdrawn = 40.2 } ]
                    for _ in 1..120 do
                        randomGoals () ]

              for goals in cases do
                  // The live viewer only knows the goals seen so far.
                  let at phase (seconds: float) =
                      let known =
                          goals
                          |> List.filter (fun goal -> goal.Seconds <= seconds)
                          |> List.map (fun goal ->
                              if goal.Withdrawn <= seconds then
                                  goal
                              else
                                  { goal with
                                      Withdrawn = Double.PositiveInfinity })

                      BoardSchedule.channel config phase known seconds

                  for phase in [ 0; config.FasciaPhaseSlots ] do
                      let mutable previous = at phase 0.0

                      for tick in 1..6000 do
                          let current = at phase (float tick * step)
                          let mutable changed = 0

                          for sample in 0..19 do
                              let position = (float32 sample + 0.5f) / 20.0f

                              if layerAt current position <> layerAt previous position then
                                  changed <- changed + 1

                          if float changed / 20.0 > limit then
                              failtest $"cut at {float tick * step} s, phase {phase}, goals {goals}"

                          previous <- current)
          testCase "goals are stamped on the viewer's clock, whatever speed the match plays at" (fun _ ->
              let config = shipped.Value
              let tracker = BoardGoalTracker()
              tracker.Observe(0.0, 50.0, 0, 0, "a")

              // Twelve times real speed at sixty frames a second.
              for frame in 1..240 do
                  let score = if frame >= 60 then 1 else 0
                  tracker.Observe(float frame * 0.2, 50.0 + float frame / 60.0, score, 0, "a")

              Expect.equal tracker.Goals [ scored 51.0 true ] "seen a second into the viewing"

              Expect.equal
                  (BoardSchedule.channel config 0 tracker.Goals 60.0).Current
                  (BoardLayers.goalHome config)
                  "still on screen nine seconds later")
          testCase "only a score seen rising live is a goal" (fun _ ->
              let tracker = BoardGoalTracker()
              tracker.Observe(0.0, 10.0, 0, 0, "a")
              tracker.Observe(1.0, 11.0, 0, 0, "a")
              tracker.Observe(1.5, 11.5, 1, 0, "a")
              Expect.equal tracker.Goals [ scored 11.5 true ] "live goal"

              tracker.Observe(2.5, 12.5, 0, 0, "a")

              Expect.equal
                  tracker.Goals
                  [ { scored 11.5 true with
                        Withdrawn = 12.5 } ]
                  "a disallowed goal slides off"

              tracker.Observe(900.0, 13.0, 1, 2, "a")
              Expect.equal tracker.Goals.Length 1 "a seek invents no goal"

              tracker.Observe(901.0, 14.0, 1, 3, "a")
              Expect.equal tracker.Goals.Head (scored 14.0 false) "live again after the seek"

              tracker.Observe(300.0, 15.0, 1, 3, "a")
              Expect.isEmpty tracker.Goals "a rewind forgets"

              tracker.Observe(301.0, 16.0, 4, 4, "b")
              Expect.isEmpty tracker.Goals "another fixture invents no goal") ]

let private configTests =
    testList
        "config"
        [ testCase "every shipped rotation slot has a strip layer" (fun _ ->
              let config = shipped.Value
              let pixels = BoardArt.strips config typefaces.Value fixture
              Expect.equal pixels.Layers (BoardLayers.count config) "one layer per creative"

              for slot in config.Rotation do
                  Expect.isLessThan
                      (BoardLayers.ofSlot slot)
                      (BoardLayers.goalHome config)
                      "rotation never shows a takeover")
          testCase "invalid authoring is rejected with its reason" (fun _ ->
              let config = shipped.Value

              let rejected (reason: string) value =
                  match BoardConfig.validate value with
                  | Ok _ -> failtest $"accepted a config that breaks {reason}"
                  | Error error -> Expect.stringContains error reason "reason"

              rejected
                  "slotSeconds"
                  { config with
                      SlotSeconds = config.SlideSeconds }

              rejected "rotation is empty" { config with Rotation = [||] }
              rejected "both rings" { config with FasciaPhaseSlots = 0 }
              // Never the same when at rest, but both slide through one creative at every change of slot.
              rejected "both rings" { config with FasciaPhaseSlots = 3 }

              rejected
                  "#RRGGBB"
                  { config with
                      Sponsors =
                          [| { config.Sponsors[0] with
                                 Ground = "#12345678" } |] }

              rejected
                  "mark"
                  { config with
                      Sponsors =
                          [| { config.Sponsors[0] with
                                 Mark = "swoosh" } |] })
          testCase "bad files are errors, never exceptions" (fun _ ->
              let text = File.ReadAllText(asset [ "MatchViewer"; "Boards"; "boards.json" ])

              for broken in
                  [ "{"
                    "{}"
                    text.Replace("\"home\"", "\"nobody\"")
                    text.Replace("\"slotSeconds\"", "\"slots\"")
                    text.Replace("\"#0D3B2E\"", "null")
                    text.Replace("\"arc\"", "null")
                    text.Replace("\"GOAL\"", "null") ] do
                  Expect.isError (BoardConfig.parse broken) "rejected"

              Expect.isError (BoardConfig.load (asset [ "absent.json" ])) "missing file") ]

let private artTests =
    testSequenced
    <| testList
        "art"
        [ testCase "every mip level of every layer is present" (fun _ ->
              let pixels = BoardArt.strips shipped.Value typefaces.Value fixture
              Expect.equal (pixels.Width, pixels.Height) (800, 90) "one texel per diode"

              let expected =
                  List.sum
                      [ for level in 0 .. pixels.Levels - 1 ->
                            max 1 (800 >>> level) * max 1 (90 >>> level) * 4 * pixels.Layers ]

              Expect.equal pixels.Data.Length expected "packed levels"
              Expect.equal (800 >>> (pixels.Levels - 1)) 1 "down to one texel")
          testCase "halving an odd number of rows does not walk the artwork off centre" (fun _ ->
              let pixels = BoardArt.strips shipped.Value typefaces.Value fixture

              let size level =
                  max 1 (800 >>> level), max 1 (90 >>> level)

              let start level =
                  List.sum [ for l in 0 .. level - 1 -> let w, h = size l in w * h * 4 * pixels.Layers ]

              let moment level layer =
                  let w, h = size level
                  let first = start level + layer * w * h * 4

                  List.sum
                      [ for y in 0 .. h - 1 do
                            for x in 0 .. w - 1 ->
                                linear pixels.Data[first + (y * w + x) * 4 + 1] * (float y + 0.5) / float h ]
                  / float (w * h)

              for layer in 0 .. pixels.Layers - 1 do
                  // Level 2 takes 45 rows to 22, the first halving with no exact pairs.
                  let drift = abs (moment 2 layer - moment 0 layer) / max 0.01 (moment 0 layer)
                  Expect.isLessThan drift 0.006 $"layer {layer}")
          testCase "nothing but ground reaches a strip's top and side edges" (fun _ ->
              let pixels =
                  BoardArt.strips
                      shipped.Value
                      typefaces.Value
                      { fixture with
                          Home = "Atl\u00c9tico \u00c1\u00d1\u00d6"
                          Away = "\u00c9\u00c2\u00dc City" }

              for layer in 0 .. pixels.Layers - 1 do
                  let pixel x y =
                      let at = (layer * 800 * 90 + y * 800 + x) * 4
                      pixels.Data[at .. at + 2]

                  let ground = pixel 0 0

                  for x in 0..799 do
                      Expect.equal (pixel x 0) ground $"layer {layer}: clipped at the top at {x}"

                  // Panels wider than their creative repeat the edge column, and mips widen it to eight texels.
                  for y in 0..89 do
                      for x in [ 0; 7; 792; 799 ] do
                          Expect.equal (pixel x y) ground $"layer {layer}: side {x},{y}")
          testCase "away creatives wear the away club's colour unless it is the home club's" (fun _ ->
              let colour packed =
                  fst (BoardArt.awayColours { fixture with AwayPrimary = packed })

              Expect.equal (colour 0x1457A6u) (Color.rgb 0x14uy 0x57uy 0xA6uy) "own colour"

              let whiteHome =
                  { fixture with
                      HomePrimary = Vector3.One
                      AwayPrimary = 0xFFFFFFu }

              let ground, text = BoardArt.awayColours whiteHome
              Expect.isGreaterThan (BoardArt.contrast ground Color.White) 3.0f "two white clubs stay apart"
              Expect.isGreaterThanOrEqual (BoardArt.contrast ground text) 3.0f "readable"

              let away (f: BoardFixture) =
                  let pixels = BoardArt.strips shipped.Value typefaces.Value f
                  let at = BoardLayers.away * 800 * 90 * 4
                  pixels.Data[at .. at + 2]

              Expect.equal (away fixture) [| 0x14uy; 0x57uy; 0xA6uy |] "the strip uses it")
          testCase "mips keep linear brightness instead of darkening the artwork" (fun _ ->
              let pixels =
                  BoardArt.scoreboard
                      shipped.Value
                      typefaces.Value
                      fixture
                      { HomeScore = 1
                        AwayScore = 0
                        Minute = 12
                        GoalHome = ValueSome true }

              let level = 5

              let offset =
                  List.sum [ for l in 0 .. level - 1 -> (pixels.Width >>> l) * (pixels.Height >>> l) * 4 ]

              let mean start count =
                  Array.init count (fun i -> linear pixels.Data[start + i * 4 + 1])
                  |> Array.average

              let sharp = mean 0 (pixels.Width * pixels.Height)
              let small = mean offset ((pixels.Width >>> level) * (pixels.Height >>> level))
              Expect.isGreaterThan sharp 0.04 "the creative has bright type on a dark green channel"
              Expect.isLessThan (abs (small - sharp)) 0.002 "same light at 32 times smaller")
          testCase "ink reads on any club colour" (fun _ ->
              for r in 0..5 do
                  for g in 0..5 do
                      for b in 0..5 do
                          let ground = Color.rgb (byte (r * 51)) (byte (g * 51)) (byte (b * 51))
                          let ink = BoardArt.readableInk ground ground
                          Expect.isGreaterThanOrEqual (BoardArt.contrast ground ink) 3.0f $"{ground}") ]

let tests =
    testList "FootballEngine.Client.Match3D boards" [ depthTests; runTests; scheduleTests; configTests; artTests ]
