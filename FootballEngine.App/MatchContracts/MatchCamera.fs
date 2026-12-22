namespace FootballEngine.Client.Views.Components

open System

type VisualQuality =
    | Low
    | Balanced
    | Ultra
    | Capture

[<Struct>]
type Camera2D =
    { CenterX: float32
      CenterY: float32
      Zoom: float32 }

module Camera2D =

    let private clamp low high value = MathF.Max(low, MathF.Min(high, value))

    let translation camera =
        525.0f - camera.CenterX * camera.Zoom, 340.0f - camera.CenterY * camera.Zoom
