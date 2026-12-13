module FootballEngine.Client.Tests.MatchHudTests

open System
open System.Runtime.InteropServices
open Expecto
open SkiaSharp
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
      IsSidelined = false }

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
          Height = 0.0 }
      Officials = [||]
      TimeSeconds = 1.1
      HomeScore = 0
      AwayScore = 0
      AttackingClubId = None
      Momentum = 0.0
      Situation = MatchSituation.Live
      HomeName = "Home FC"
      AwayName = "Away FC"
      CompetitionName = Some "LEAGUE" }

let private stats: MatchHudStats =
    { HomeShortName = "HOM"
      AwayShortName = "AWY"
      Period = FirstHalf
      HomeColor = 0xC93643u
      AwayColor = 0x1457A6u
      Clock = Regulation(0, 1) }

let private snapshot =
    { Frame = frame
      Stats = stats
      Performance = Some(120.0, 8.33) }

let private regions next =
    MatchHudInvalidation.regions 1160 698 (Some snapshot) next

let private pixels (hud: RetainedMatchHud) height =
    let result = Array.zeroCreate<byte> (hud.RowBytes * height)
    Marshal.Copy(hud.Pixels, result, 0, result.Length)
    result

let tests =
    testSequenced
    <| testList
        "MatchHud"
        [ testCase "first image and resize initialize every pixel" (fun _ ->
              for width, height in [ 1160, 698; 800, 520 ] do
                  Expect.equal
                      (MatchHudInvalidation.regions width height None snapshot)
                      [| SKRectI(0, 0, width, height) |]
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

              try
                  hud.Update(frame, stats, snapshot.Performance, None) |> ignore

                  Theme.currentTokens.Value <-
                      { oldTokens with
                          Colors =
                              { oldTokens.Colors with
                                  Accent = "#FF0077" } }

                  Expect.equal
                      (hud.Update(frame, stats, snapshot.Performance, None))
                      [| SKRectI(0, 0, 1160, 698) |]
                      "theme revision"

                  Localization.setActive (if oldLocale = Locale.Es then Locale.En else Locale.Es)

                  Expect.equal
                      (hud.Update(frame, stats, snapshot.Performance, None))
                      [| SKRectI(0, 0, 1160, 698) |]
                      "locale revision"
              finally
                  Theme.currentTokens.Value <- oldTokens
                  Localization.setActive oldLocale)
          testCase "the play reading repaints the whole image while on and on the frame it goes off" (fun _ ->
              use hud = new RetainedMatchHud(600, 400)
              let whole = [| SKRectI(0, 0, 600, 400) |]
              let mutable drawn = 0
              let overlay = Some(fun (_: SKCanvas) -> drawn <- drawn + 1)
              hud.Update(frame, stats, snapshot.Performance, None) |> ignore

              Expect.isEmpty
                  (hud.Update(frame, stats, snapshot.Performance, None))
                  "an unchanged frame repaints nothing"

              Expect.equal
                  (hud.Update(frame, stats, snapshot.Performance, overlay))
                  whole
                  "the reading moves with the camera"

              Expect.equal (hud.Update(frame, stats, snapshot.Performance, overlay)) whole "every frame while it is on"
              Expect.equal drawn 2 "the reading is drawn on each of those frames"
              Expect.equal (hud.Update(frame, stats, snapshot.Performance, None)) whole "turning it off clears it"

              Expect.isEmpty
                  (hud.Update(frame, stats, snapshot.Performance, None))
                  "then the widgets go back to dirty regions")
          testCase "incremental pixels equal a full repaint including overlap and carrier removal" (fun _ ->
              for width, height in [ 1160, 698; 600, 400 ] do
                  use retained = new RetainedMatchHud(width, height)
                  retained.Update(frame, stats, snapshot.Performance, None) |> ignore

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
                      retained.Update(next.Frame, next.Stats, next.Performance, None) |> ignore
                      use fresh = new RetainedMatchHud(width, height)
                      fresh.Update(next.Frame, next.Stats, next.Performance, None) |> ignore
                      let actual, expected = pixels retained height, pixels fresh height
                      // Skia's clipped round-rect raster path can round an antialiased edge by one byte.
                      match
                          Array.zip actual expected
                          |> Array.tryFindIndex (fun (a, b) -> abs (int a - int b) > 1)
                      with
                      | Some index ->
                          failtestf
                              "dirty pixel differs at %dx%d: (%d,%d) channel %d, actual %d expected %d"
                              width
                              height
                              ((index / 4) % width)
                              (index / retained.RowBytes)
                              (index % 4)
                              actual[index]
                              expected[index]
                      | None -> ()) ]
