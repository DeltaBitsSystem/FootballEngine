namespace FootballEngine.Client.Match3D

open System
open Fenix.Engine.Core
open Fenix.Engine.Render.WebGPU
open FootballEngine.Settings

/// Every quality number of the 3D viewer that a tier may change. A number belongs here only if a pass reads it.
type ViewerQuality =
    {
        Name: string
        /// Share of the window's width and height at which the ground is drawn; the panels above stay at full size.
        RenderScale: float32
        /// Scene MSAA sample count (WebGPU supports 1 or 4).
        Samples: int
        /// Whether temporal anti-aliasing and upscaling reconstructs the scene to display size.
        TemporalUpscaling: bool
        /// Post-tonemap RCAS sharpening strength, 0 (off) to 1.
        Sharpness: float32
        /// GPU-timed dynamic resolution bounds used during live play (disabled during pinned captures).
        DynamicResolution: DynamicResolutionSettings option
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
          Samples = 4
          TemporalUpscaling = true
          Sharpness = 0.22f
          DynamicResolution = Some(DynamicResolution.forBudget 12.0f 0.85f 1.0f)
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
            // Three quarters of the pixels, temporally reconstructed to native sharpness.
            RenderScale = 0.85f
            Sharpness = 0.28f
            DynamicResolution = Some(DynamicResolution.forBudget 13.0f 0.72f 1.0f)
            BloomMips = 5 }

    let medium =
        { high with
            Name = "medium"
            // Half the pixels, and shirt numbers still read from the broadcast camera.
            RenderScale = 0.70f
            Sharpness = 0.32f
            DynamicResolution = Some(DynamicResolution.forBudget 14.0f 0.60f 0.85f)
            BloomMips = 4 }

    let low =
        { medium with
            Name = "low"
            // A third of the pixels and single-sampled color, for graphics built into the processor.
            RenderScale = 0.58f
            Samples = 1
            Sharpness = 0.35f
            DynamicResolution = Some(DynamicResolution.forBudget 14.5f 0.50f 0.72f)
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

    /// Even scene dimensions for an arbitrary render scale; degenerates gracefully to 1x1 for tiny surfaces.
    let sceneSizeFor (scale: float32) (width: int) (height: int) =
        if width <= 1 || height <= 1 then
            struct (max 1 width, max 1 height)
        else
            DynamicResolution.dimensions scale width height

    /// The size of the scene behind a window of this many pixels at the tier's nominal render scale.
    let sceneSize (quality: ViewerQuality) (width: int) (height: int) =
        sceneSizeFor quality.RenderScale width height

    let validate (quality: ViewerQuality) : string list =
        let within low high (value: float32) =
            Single.IsFinite value && value >= low && value <= high

        [ if not (within 0.5f 2.0f quality.RenderScale) then
              yield "RenderScale must be between 0.5 and 2."
          if quality.Samples <> 1 && quality.Samples <> 4 then
              yield "Samples must be 1 or 4."
          if not (within 0.0f 1.0f quality.Sharpness) then
              yield "Sharpness must be between 0 and 1."
          match quality.DynamicResolution with
          | Some drs ->
              match DynamicResolution.validate drs with
              | Ok _ -> ()
              | Error message -> yield message
          | None -> ()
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
              Radius = quality.AoRadiusMetres
              Nearest = 0f }
          Sharpness = quality.Sharpness }
