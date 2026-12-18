namespace FootballEngine.Client.Match3D

open Fenix.Engine.Core

type FrameTarget =
    | ShadowStaticCache
    | ShadowMap
    | SceneColor
    | SceneDepth
    | HdrScene
    | BloomChain
    | PitchControlField
    | HudImage
    | SurfaceColor

type FramePass =
    | ShadowPass
    | PitchControlPass
    | MainPass
    | BloomPass
    | OutputPass

/// The frame is a fixed list of passes; new features (night lights, crowd, weather) are new entries here, and
/// Fenix's `FramePlan` keeps the order honest about who produces what.
module StadiumFrame =
    /// Targets valid before the frame begins: the static shadow cache persists across frames once rendered, and
    /// the HUD image is uploaded from the CPU before encoding.
    let external = [ ShadowStaticCache; HudImage ]

    let outputs = [ SurfaceColor ]

    let passes: PassIo<FramePass, FrameTarget> list =
        [ { Pass = ShadowPass
            Reads = [ ShadowStaticCache ]
            Writes = [ ShadowMap ] }
          { Pass = PitchControlPass
            Reads = []
            Writes = [ PitchControlField ] }
          // The MSAA colour resolves into the HDR scene target inside the main pass.
          { Pass = MainPass
            // The surround map is part of the static cache and is sampled directly, without a per-frame copy.
            Reads = [ ShadowMap; ShadowStaticCache; PitchControlField ]
            Writes = [ SceneColor; SceneDepth; HdrScene ] }
          { Pass = BloomPass
            Reads = [ HdrScene ]
            Writes = [ BloomChain ] }
          { Pass = OutputPass
            Reads = [ HdrScene; SceneDepth; BloomChain; HudImage ]
            Writes = [ SurfaceColor ] } ]

    let validate plan = FramePlan.create external outputs plan

    let plan = validate passes
