module FootballEngine.Client.Tests.MatchHudTests

open System
open Expecto
open Fenix.Core
open Fenix.Render
open Fenix.Render.Testing
open FootballEngine
open FootballEngine.Client.Match3D
open FootballEngine.Client.Views.Components
open FootballEngine.LiveMatch

let private player: RenderPlayer =
    { Id = (PlayerId 1)
      Position = Vector2.zero
      Height = 0.0
      VelocityZ = 0.0
      Velocity = Vector2.zero
      Acceleration = Vector2.zero
      BodyFacing = 0.0
      AngularVelocity = 0.0
      TravelDistance = 0.0
      State = Idle
      VisualSlot = 0
      ShortName = "PLAYER"
      Condition = 90
      IsHome = true
      HasBall = true
      IsSidelined = false
      RestartRole = RestartRoleVisual.NoRestartRole }

let private frame: RenderFrame =
    { Players = [| player |]
      Ball =
        { Position = Vector2.zero
          Velocity = Vector2.zero
          VelocityZ = 0.0
          Orientation = System.Numerics.Quaternion.Identity
          AngularVelocity = System.Numerics.Vector3.Zero
          Radius = 0.11
          FootMotion = None
          Held = false
          Height = 0.0 }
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
      CompetitionName = Some "LEAGUE" }

let private stats: MatchHudStats =
    { HomeShortName = "HOM"
      AwayShortName = "AWY"
      Period = FirstHalf
      HomeColor = 0xC93643u
      AwayColor = 0x1457A6u
      HomeKit =
        { Primary = "#C93643"
          Secondary = "#FFFFFF"
          Trim = "#141820"
          Pattern = FootballEngine.Domain.Stripes }
      AwayKit =
        { Primary = "#1457A6"
          Secondary = "#FFFFFF"
          Trim = "#141820"
          Pattern = FootballEngine.Domain.Plain }
      Clock = Regulation(0, 1) }

let private snapshot =
    { Frame = frame
      Stats = stats
      Performance = Some(120.0, 8.33)
      Face = None }

let private regions next =
    MatchHudInvalidation.regions 1160 698 (Some snapshot) next

let private hudRect left top right bottom : HudRect =
    { Left = left
      Top = top
      Right = right
      Bottom = bottom }

let tests =
    testSequenced
    <| testList
        "MatchHud"
        [ testCase "first image and resize initialize every pixel" (fun _ ->
              for width, height in [ 1160, 698; 800, 520 ] do
                  Expect.equal
                      (MatchHudInvalidation.regions width height None snapshot)
                      [| hudRect 0 0 width height |]
                      "full initialization")
          testCase "unchanged visible state has no upload" (fun _ ->
              Expect.isEmpty
                  (regions
                      { snapshot with
                          Frame =
                              { frame with
                                  TimeSeconds = 1.9
                                  Momentum = 0.2 } })
                  "fractional clock and invisible data do not repaint")
          testCase "clock and performance invalidate only their small widgets" (fun _ ->
              for next in
                  [ { snapshot with
                        Stats = { stats with Clock = Regulation(0, 2) } }
                    { snapshot with
                        Performance = Some(144.0, 6.94) } ] do
                  let dirty = regions next
                  Expect.equal dirty.Length 1 "one widget"
                  Expect.isLessThan (dirty[0].Width * dirty[0].Height) 15000 "not a full-frame upload")
          testCase "a face that arrives late redraws the card, and the same face does not" (fun _ ->
              let face shade =
                  Some(
                      ImageHandle
                          { Width = 1
                            Height = 1
                            Pixels = [| shade; shade; shade; 255uy |] }
                  )

              let regionsFrom before after =
                  MatchHudInvalidation.evaluate 1280 720 MatchHudInsets.zero (Some before) after
                  |> snd

              let shown = { snapshot with Face = face 90uy }
              Expect.equal (regionsFrom snapshot shown).Length 1 "only the card, once its face is drawn"
              Expect.isEmpty (regionsFrom shown shown) "nothing for the face already there"
              Expect.equal (regionsFrom shown { snapshot with Face = face 91uy }).Length 1 "the card, for another man")
          testCase
              "raw simulation TimeSeconds never leaks into BroadcastClock or invalidates the scoreboard clock"
              (fun _ ->
                  // Even if simulation TimeSeconds jumps past 108 minutes (e.g. including 15 min half-time), the HUD clock
                  // reads strictly from BroadcastClock, never RenderFrame.TimeSeconds.
                  Expect.isEmpty
                      (regions
                          { snapshot with
                              Frame = { frame with TimeSeconds = 6500.0 } })
                      "raw simulation time does not repaint the scoreboard clock"

                  let secondHalfAfterBreak: LiveClock =
                      { Elapsed = 64 * 60 * 40 * 1<FootballEngine.Core.Match.subtick>
                        PlayClockSeconds = 49 * 60 + 23
                        DisplayMinute = 49
                        StoppageMinute = None
                        Period = SecondHalf
                        Shootout = None }

                  Expect.equal
                      (BroadcastClock.fromLiveClock secondHalfAfterBreak |> BroadcastClock.format)
                      "49:23"
                      "second half clock never adds the 15-minute half-time break"

                  let stoppageEnd: LiveClock =
                      { Elapsed = 108 * 60 * 40 * 1<FootballEngine.Core.Match.subtick>
                        PlayClockSeconds = 93 * 60 + 12
                        DisplayMinute = 90
                        StoppageMinute = Some 3
                        Period = SecondHalf
                        Shootout = None }

                  Expect.equal
                      (BroadcastClock.fromLiveClock stoppageEnd |> BroadcastClock.format)
                      "90+3'"
                      "second-half stoppage formats as 90+3', never 108:xx")
          testCase "a shootout kick repaints the clock widget, where the shootout score replaces the time" (fun _ ->
              let shootout =
                  { snapshot with
                      Stats =
                          { stats with
                              Period = PenaltyShootout
                              Clock = ShootoutClock(1, 0) } }

              let next =
                  { shootout with
                      Stats =
                          { shootout.Stats with
                              Clock = ShootoutClock(1, 1) } }

              let dirty = MatchHudInvalidation.regions 1160 698 (Some shootout) next
              Expect.equal dirty.Length 1 "one widget"
              Expect.isLessThan (dirty[0].Width * dirty[0].Height) 15000 "the clock widget, not a full frame")
          testCase "moving minimap is updated without repainting all match text" (fun _ ->
              let next =
                  { snapshot with
                      Frame =
                          { frame with
                              Players =
                                  [| { player with
                                         Position = { X = 4.0; Y = 2.0 } } |] } }

              let dirty = regions next
              Expect.equal dirty.Length 1 "minimap only"
              Expect.isLessThan (dirty[0].Width * dirty[0].Height) 30000 "bounded moving region")
          testCase "carrier loss clears the old card and selection ring" (fun _ ->
              Expect.equal
                  (regions
                      { snapshot with
                          Frame =
                              { frame with
                                  Players = [| { player with HasBall = false } |] } })
                      .Length
                  2
                  "card and minimap")
          testCase "team colours invalidate the scoreboard and the minimap" (fun _ ->
              Expect.equal
                  (regions
                      { snapshot with
                          Stats = { stats with HomeColor = 0xFFFFFFu } })
                      .Length
                  2
                  "score and minimap")
          testCase "theme and language changes repaint the entire retained image" (fun _ ->
              let oldTokens = Theme.currentTokens.Value
              let oldLocale = Localization.active ()
              use hud = new RetainedMatchHud(1160, 698)
              let canvas = RecordingCanvas()

              try
                  hud.Update(canvas, frame, stats, snapshot.Performance, None, None) |> ignore

                  Theme.currentTokens.Value <-
                      { oldTokens with
                          Colors =
                              { oldTokens.Colors with
                                  Accent = "#FF0077" } }

                  Expect.equal
                      (hud.Update(canvas, frame, stats, snapshot.Performance, None, None))
                      [| hudRect 0 0 1160 698 |]
                      "theme revision"

                  Localization.setActive (if oldLocale = Locale.Es then Locale.En else Locale.Es)

                  Expect.equal
                      (hud.Update(canvas, frame, stats, snapshot.Performance, None, None))
                      [| hudRect 0 0 1160 698 |]
                      "locale revision"
              finally
                  Theme.currentTokens.Value <- oldTokens
                  Localization.setActive oldLocale)
          testCase "the HUD names the authoritative period in the player's language" (fun _ ->
              let before = Localization.active ()

              try
                  for locale, expected in
                      [ Locale.Es, [ "1T"; "2T"; "DESC"; "1TE" ]
                        Locale.En, [ "1H"; "2H"; "HT"; "ET1" ] ] do
                      Localization.setActive locale

                      let shown =
                          [ MatchPeriod.FirstHalf
                            MatchPeriod.SecondHalf
                            MatchPeriod.HalfTimeInterval
                            MatchPeriod.ExtraTimeFirstHalf ]
                          |> List.map MatchHudRenderer.periodLabel

                      Expect.equal shown expected $"{locale}"
              finally
                  Localization.setActive before)
          testCase "the play reading repaints the whole image while on and on the frame it goes off" (fun _ ->
              use hud = new RetainedMatchHud(600, 400)
              let canvas = RecordingCanvas()
              let whole = [| hudRect 0 0 600 400 |]
              let mutable drawn = 0
              let overlay = Some(fun (_: ICanvas) -> drawn <- drawn + 1)
              hud.Update(canvas, frame, stats, snapshot.Performance, None, None) |> ignore

              Expect.isEmpty
                  (hud.Update(canvas, frame, stats, snapshot.Performance, None, None))
                  "an unchanged frame repaints nothing"

              Expect.equal
                  (hud.Update(canvas, frame, stats, snapshot.Performance, None, overlay))
                  whole
                  "the reading moves with the camera"

              Expect.equal
                  (hud.Update(canvas, frame, stats, snapshot.Performance, None, overlay))
                  whole
                  "every frame while it is on"

              Expect.equal drawn 2 "the reading is drawn on each of those frames"

              Expect.equal
                  (hud.Update(canvas, frame, stats, snapshot.Performance, None, None))
                  whole
                  "turning it off clears it"

              Expect.isEmpty
                  (hud.Update(canvas, frame, stats, snapshot.Performance, None, None))
                  "then the widgets go back to dirty regions")
          testCase "incremental redraws match a fresh full repaint including overlap and carrier removal" (fun _ ->
              for width, height in [ 1160, 698; 600, 400 ] do
                  use retained = new RetainedMatchHud(width, height)
                  let retainedCanvas = RecordingCanvas()

                  retained.Update(retainedCanvas, frame, stats, snapshot.Performance, None, None)
                  |> ignore

                  let updates =
                      [ { snapshot with
                            Frame =
                                { frame with
                                    HomeScore = 1
                                    TimeSeconds = 2.0
                                    Players = [| { player with Condition = 44 } |] } }
                        { snapshot with
                            Stats = { stats with HomeColor = 0xF0F0F0u }
                            Frame = { frame with Players = [||] } }
                        snapshot ]

                  for next in updates do
                      retainedCanvas.Clear()

                      retained.Update(retainedCanvas, next.Frame, next.Stats, next.Performance, next.Face, None)
                      |> ignore

                      use fresh = new RetainedMatchHud(width, height)
                      let freshCanvas = RecordingCanvas()

                      fresh.Update(freshCanvas, next.Frame, next.Stats, next.Performance, next.Face, None)
                      |> ignore

                      Expect.equal retainedCanvas.Ops freshCanvas.Ops $"dirty redraw matches fresh at {width}x{height}")
          testCase "insets keep FPS, carrier card and minimap clear of the dock and right panel" (fun _ ->
              let insets: MatchHudInsets = { Right = 360.0f; Bottom = 58.0f }
              let width, height = 1600, 1000
              let scale = MatchHudLayout.scale width
              let fpsRight = (MatchHudLayout.fpsX width insets + MatchHudLayout.fpsWidth) * scale

              let mapBottom =
                  (MatchHudLayout.mapYWith width height insets + MatchHudLayout.mapHeight) * scale

              let carrierBottom =
                  (MatchHudLayout.carrierYWith width height insets + 104.0f) * scale

              Expect.isLessThanOrEqual fpsRight (float32 width - insets.Right) "FPS pill stays left of side panel"
              Expect.isLessThanOrEqual mapBottom (float32 height - insets.Bottom) "minimap stays above dock"
              Expect.isLessThanOrEqual carrierBottom (float32 height - insets.Bottom) "carrier stays above dock"

              use retained = new RetainedMatchHud(width, height)
              let canvas = RecordingCanvas()

              let dirty =
                  retained.Update(canvas, frame, stats, snapshot.Performance, None, None, insets)

              Expect.equal dirty [| hudRect 0 0 width height |] "initial render with insets"

              Expect.isEmpty
                  (retained.Update(canvas, frame, stats, snapshot.Performance, None, None, insets))
                  "unchanged with insets")
          testCase "PitchControlPack packs active players and skips sidelined up to 22" (fun _ ->
              let dst =
                  Array.zeroCreate<System.Numerics.Vector4> PitchControlPack.ComputeVectorCount

              let sidelined =
                  { player with
                      Id = PlayerId 2
                      IsSidelined = true }

              let away =
                  { player with
                      Id = PlayerId 3
                      IsHome = false
                      Position = { X = 10.0; Y = -5.0 } }

              let testFrame =
                  { frame with
                      Players = [| player; sidelined; away |] }

              let count = PitchControlPack.packInto dst testFrame
              Expect.equal count 2 "only non-sidelined players packed"
              Expect.equal dst[3].X 1.0f "home flag for player 1"
              Expect.equal dst[4].X 10.0f "away player X"
              Expect.equal dst[5].X 0.0f "away flag for player 3"
              Expect.equal dst[7].Z 0.0f "unused slot marked inactive")

          testCase "the chance chart keeps its minute ticks below the axis, clear of the lines" (fun _ ->
              let canvas = RecordingCanvas()

              let bounds: Fenix.Core.Rect =
                  { X = 10f
                    Y = 20f
                    Width = 300f
                    Height = 104f }

              let chart: FootballEngine.Views.ChanceChart =
                  { Now = 30.0
                    Span = 90.0
                    Top = 1.0
                    Home = [ 12.0, 0.0; 12.0, 0.3 ], Fenix.Core.Color.rgb 255uy 255uy 255uy
                    Away = [], Fenix.Core.Color.rgb 0uy 160uy 80uy
                    Goals = [] }

              FootballEngine.Views.ChanceChart.paint canvas bounds chart

              let axisY =
                  canvas.Ops
                  |> List.pick (function
                      | OpLine(a, b, _) when a.Y = b.Y && b.X - a.X = bounds.Width -> Some a.Y
                      | _ -> None)

              let lowestLine =
                  canvas.Ops
                  |> List.choose (function
                      | OpLine(a, b, _) -> Some(max a.Y b.Y)
                      | _ -> None)
                  |> List.max

              let ticks =
                  canvas.Ops
                  |> List.choose (function
                      | OpText(text, origin, style) when text.EndsWith "'" -> Some(text, origin.Y - style.Size * 0.8f)
                      | _ -> None)

              Expect.equal (ticks |> List.map fst) [ "0'"; "45'"; "90'" ] "every minute tick is drawn"

              for text, top in ticks do
                  Expect.isGreaterThan top axisY $"{text} starts below the axis"
                  Expect.isGreaterThan top lowestLine $"{text} is clear of every line"
                  Expect.isLessThanOrEqual (top + 10f) (bounds.Y + bounds.Height) $"{text} stays inside the plot") ]
