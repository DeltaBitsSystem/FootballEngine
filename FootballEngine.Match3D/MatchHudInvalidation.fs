namespace FootballEngine.Client.Match3D

open System
open Fenix.Core
open FootballEngine.Client.Views.Components

[<Struct>]
type MatchHudInsets = { Right: float32; Bottom: float32 }

module MatchHudInsets =
    let zero = { Right = 0.0f; Bottom = 0.0f }

[<Struct>]
type MatchHudDirty =
    { Scoreboard: bool
      Clock: bool
      Performance: bool
      Carrier: bool
      Minimap: bool
      All: bool }

module MatchHudDirty =
    let all =
        { Scoreboard = true
          Clock = true
          Performance = true
          Carrier = true
          Minimap = true
          All = true }

type MatchHudSnapshot =
    {
        Frame: RenderFrame
        Stats: MatchHudStats
        Performance: (float * float) option
        /// The face of whoever has the ball, once it is drawn.
        Face: ImageHandle option
    }

[<Struct>]
type HudRect =
    { Left: int
      Top: int
      Right: int
      Bottom: int }

    member this.Width = max 0 (this.Right - this.Left)
    member this.Height = max 0 (this.Bottom - this.Top)

    member this.IntersectsWith(other: HudRect) =
        this.Left < other.Right
        && this.Right > other.Left
        && this.Top < other.Bottom
        && this.Bottom > other.Top

module MatchHudLayout =
    let scale width =
        max 0.88f (min 1.3f (float32 width / 1536.0f))

    let scoreX = 18.0f
    let top = 18.0f
    let scoreWidth = 430.0f
    let scoreHeight = 64.0f
    let fpsWidth = 148.0f
    let fpsHeight = 30.0f

    let mapWidth = 238.0f
    let mapHeight = 128.0f

    let fpsX width (insets: MatchHudInsets) =
        let s = scale width
        let rightMargin = insets.Right / s
        max (scoreX + scoreWidth + 12.0f) (float32 width / s - rightMargin - fpsWidth - 18.0f)

    let carrierYWith width height (insets: MatchHudInsets) =
        let s = scale width
        let bottomMargin = insets.Bottom / s
        float32 height / s - bottomMargin - 120.0f

    let carrierY width height =
        carrierYWith width height MatchHudInsets.zero

    // Bottom centre of the visible pitch, clear of the bottom dock and right panel.
    let mapXWith width (insets: MatchHudInsets) =
        let s = scale width
        let rightMargin = insets.Right / s
        (float32 width / s - rightMargin - mapWidth) / 2.0f

    let mapX width = mapXWith width MatchHudInsets.zero

    let mapYWith width height (insets: MatchHudInsets) =
        let s = scale width
        let bottomMargin = insets.Bottom / s
        float32 height / s - bottomMargin - mapHeight - 16.0f

    let mapY width height =
        mapYWith width height MatchHudInsets.zero

    // Include the antialiasing fringe so partial uploads cannot leave stale edge pixels.
    let rectangle width height x y w h =
        let scale = scale width

        { Left = max 0 (int (MathF.Floor(x * scale)) - 2)
          Top = max 0 (int (MathF.Floor(y * scale)) - 2)
          Right = min width (int (MathF.Ceiling((x + w) * scale)) + 2)
          Bottom = min height (int (MathF.Ceiling((y + h) * scale)) + 2) }

module MatchHudInvalidation =
    let private carrier (frame: RenderFrame) =
        frame.Players
        |> Array.tryFind _.HasBall
        |> Option.map (fun player -> player.ShortName, player.Condition)

    let private sameMinimap (left: RenderFrame) (right: RenderFrame) =
        left.Ball.Position = right.Ball.Position
        && left.Players.Length = right.Players.Length
        && Array.forall2
            (fun (a: RenderPlayer) (b: RenderPlayer) ->
                a.Position = b.Position && a.IsHome = b.IsHome && a.HasBall = b.HasBall)
            left.Players
            right.Players

    let evaluate
        (width: int)
        (height: int)
        (insets: MatchHudInsets)
        (previous: MatchHudSnapshot option)
        (current: MatchHudSnapshot)
        : MatchHudDirty * HudRect[] =
        match previous with
        | None ->
            MatchHudDirty.all,
            [| { Left = 0
                 Top = 0
                 Right = width
                 Bottom = height } |]
        | Some previous ->
            let left, right = previous.Frame, current.Frame
            let oldStats, stats = previous.Stats, current.Stats
            let rectangle = MatchHudLayout.rectangle width height

            let scoreDirty =
                left.HomeName <> right.HomeName
                || left.AwayName <> right.AwayName
                || left.HomeScore <> right.HomeScore
                || left.AwayScore <> right.AwayScore
                || left.CompetitionName <> right.CompetitionName
                || oldStats.HomeShortName <> stats.HomeShortName
                || oldStats.AwayShortName <> stats.AwayShortName
                || oldStats.HomeColor <> stats.HomeColor
                || oldStats.HomeKit <> stats.HomeKit
                || oldStats.AwayKit <> stats.AwayKit

            let clockDirty = oldStats.Clock <> stats.Clock || oldStats.Period <> stats.Period
            let perfDirty = previous.Performance <> current.Performance
            // By identity: the pixels of one face are never rewritten, and comparing them would cost more than the card.
            let sameFace =
                match previous.Face, current.Face with
                | Some(ImageHandle before), Some(ImageHandle now) -> obj.ReferenceEquals(before.Pixels, now.Pixels)
                | None, None -> true
                | _ -> false

            let carrierDirty = carrier left <> carrier right || not sameFace

            let minimapDirty =
                not (sameMinimap left right)
                || oldStats.HomeColor <> stats.HomeColor
                || oldStats.AwayColor <> stats.AwayColor

            let scoreRect =
                rectangle MatchHudLayout.scoreX MatchHudLayout.top MatchHudLayout.scoreWidth MatchHudLayout.scoreHeight

            let clockRect =
                rectangle
                    (MatchHudLayout.scoreX + 123.0f)
                    (MatchHudLayout.top + MatchHudLayout.scoreHeight)
                    184.0f
                    35.0f

            let perfRect =
                rectangle
                    (MatchHudLayout.fpsX width insets)
                    MatchHudLayout.top
                    MatchHudLayout.fpsWidth
                    MatchHudLayout.fpsHeight

            let carrierRect =
                rectangle MatchHudLayout.scoreX (MatchHudLayout.carrierYWith width height insets) 350.0f 104.0f

            let minimapRect =
                rectangle
                    (MatchHudLayout.mapXWith width insets)
                    (MatchHudLayout.mapYWith width height insets)
                    MatchHudLayout.mapWidth
                    MatchHudLayout.mapHeight

            let regions =
                [| if scoreDirty then
                       yield scoreRect
                   if clockDirty then
                       yield clockRect
                   if perfDirty then
                       yield perfRect
                   if carrierDirty then
                       yield carrierRect
                   if minimapDirty then
                       yield minimapRect |]
                |> Array.filter (fun region -> region.Width > 0 && region.Height > 0)

            let touchesDirty (rect: HudRect) =
                regions |> Array.exists (fun d -> d.IntersectsWith rect)

            let dirty: MatchHudDirty =
                { Scoreboard = scoreDirty || touchesDirty scoreRect
                  Clock = clockDirty || touchesDirty clockRect
                  Performance = perfDirty || touchesDirty perfRect
                  Carrier = carrierDirty || touchesDirty carrierRect
                  Minimap = minimapDirty || touchesDirty minimapRect
                  All = false }

            dirty, regions

    let regions width height (previous: MatchHudSnapshot option) (current: MatchHudSnapshot) =
        snd (evaluate width height MatchHudInsets.zero previous current)
