namespace FootballEngine.Client.Match3D

open System
open Fenix.Engine.Render.WebGPU
open FootballEngine.Settings

/// Every quality number of the 3D viewer that a tier may change. A number belongs here only if a pass reads it.
type ViewerQuality =
    {
        Name: string
        /// Share of the window's width and height at which the ground is drawn; the panels above stay at full size.
        RenderScale: float32
        AoEnabled: bool
        AoRadiusMetres: float32
        AoIntensity: float32
        BloomEnabled: bool
        BloomIntensity: float32
        /// Exposed scene radiance below which a pixel contributes no glow.
        BloomThreshold: float32
        BloomKnee: float32
        BloomMips: int
        /// Share of each larger mip replaced by the upsampled smaller one; higher spreads the glow wider.
        BloomSpread: float32
    }

module ViewerQuality =
    let ultra =
        { Name = "ultra"
          RenderScale = 1.0f
          AoEnabled = true
          // Contact shade only: a metre of reach put a halo beside every thin post standing off a panel.
          AoRadiusMetres = 0.5f
          AoIntensity = 0.75f
          BloomEnabled = true
          BloomIntensity = 0.045f
          BloomThreshold = 1.2f
          BloomKnee = 0.6f
          BloomMips = 6
          BloomSpread = 0.6f }

    let high =
        { ultra with
            Name = "high"
            // Three quarters of the pixels: the softening only shows side by side.
            RenderScale = 0.86f
            BloomMips = 5 }

    let medium =
        { high with
            Name = "medium"
            // Half the pixels, and shirt numbers still read from the broadcast camera.
            RenderScale = 0.7f
            BloomMips = 4 }

    let low =
        { medium with
            Name = "low"
            // A third of the pixels, for graphics built into the processor.
            RenderScale = 0.58f
            AoEnabled = false
            BloomEnabled = false
            BloomMips = 1 }

    let presets = [ low; medium; high; ultra ]

    let ofTier (tier: ViewerQualityTier) =
        match tier with
        | ViewerQualityTier.Low -> low
        | ViewerQualityTier.Medium -> medium
        | ViewerQualityTier.High -> high
        | ViewerQualityTier.Ultra -> ultra

    /// The size of the scene behind a window of this many pixels.
    let sceneSize (quality: ViewerQuality) (width: int) (height: int) =
        let scaled pixels =
            max 1 (int (MathF.Round(float32 pixels * quality.RenderScale)))

        struct (scaled width, scaled height)

    let validate (quality: ViewerQuality) : string list =
        let within low high (value: float32) =
            Single.IsFinite value && value >= low && value <= high

        [ if not (within 0.5f 1.0f quality.RenderScale) then
              yield "RenderScale must be between 0.5 and 1."
          if not (within 0.01f 10.0f quality.AoRadiusMetres) then
              yield "AoRadiusMetres must be positive and at most 10."
          if not (within 0.0f 1.0f quality.AoIntensity) then
              yield "AoIntensity must be between 0 and 1."
          if not (within 0.0f 1.0f quality.BloomIntensity) then
              yield "BloomIntensity must be between 0 and 1."
          if not (within 0.0f Single.MaxValue quality.BloomThreshold) then
              yield "BloomThreshold must be finite and nonnegative."
          if not (within 0.0f 4.0f quality.BloomKnee) then
              yield "BloomKnee must be between 0 and 4."
          if quality.BloomMips < 1 || quality.BloomMips > 8 then
              yield "BloomMips must be between 1 and 8."
          if not (within 0.0f 1.0f quality.BloomSpread) then
              yield "BloomSpread must be between 0 and 1." ]

    /// Presets are authored data; a failure here is a programming error surfaced by tests, not a runtime fallback.
    let validated (quality: ViewerQuality) =
        match validate quality with
        | [] -> Ok quality
        | errors -> Error(String.concat "; " errors)

/// The broadcast look on Fenix's HDR output: the quality tier's bloom and ambient occlusion, then a TV camera
/// pipeline's gentle lift and lens falloff. More saturation or contrast would make kits look painted.
module BroadcastOutput =
    let grade (exposureStops: float32) : ColorGrade =
        { ColorGrade.Neutral with
            ExposureStops = exposureStops
            Saturation = 1.06f
            Contrast = 1.04f
            Vignette = 0.07f }

    let settings (lighting: HdrLightingSettings) (quality: ViewerQuality) : HdrOutputSettings =
        { ToneMapping = ToneMapping.Aces
          Grade = grade lighting.ExposureStops
          Bloom =
            { Enabled = quality.BloomEnabled
              Mips = max 1 quality.BloomMips
              Threshold = quality.BloomThreshold
              Knee = quality.BloomKnee
              Intensity = quality.BloomIntensity
              Spread = quality.BloomSpread }
          AmbientOcclusion =
            { Enabled = quality.AoEnabled
              Intensity = quality.AoIntensity
              Radius = quality.AoRadiusMetres } }
