namespace FootballEngine.Client.Match3D

open Fenix.Gpu
open Fenix.Engine.Render.WebGPU

/// What decides which passes a frame has and how large they are. When it changes, the frame is described again.
[<Struct>]
type StadiumFrameKey =
    {
        Width: int
        Height: int
        SceneWidth: int
        SceneHeight: int
        Samples: int
        Temporal: bool
        PitchControl: bool
        /// Off while inspecting assets, where panels would hide the subject.
        Hud: bool
        Output: HdrOutputShape
    }

/// Everything the passes of one frame read, once the pure scene has been uploaded.
type StadiumPicture =
    { Draws: ResizeArray<Draw<GpuMesh>>
      GrassDetail: bool
      Raining: bool
      UpdateHud: GpuEncoder -> unit }

/// What the passes draw with; it lives as long as the viewer.
type StadiumFrameParts =
    { Scene: SceneResources
      MsaaResolve: MsaaResolvePass
      Temporal: TemporalUpscalePass
      Output: HdrOutputPass
      Hud: HudOverlay
      PitchControl: PitchControlPass
      TargetFormat: TextureFormat }

/// The frame is this list of passes; new features (night lights, crowd, weather) are new entries here, and Fenix
/// keeps the order honest about who produces what.
module StadiumFrame =
    let private drawCasters (scene: SceneResources) casters (picture: StadiumPicture) (pass: RenderPass) =
        pass.SetBindGroup(0, scene.CameraGroup)

        let role =
            if casters = ShadowCasters.Dynamic then
                DynamicCaster
            else
                StaticCaster

        for draw in picture.Draws do
            if draw.Shadow = role then
                ViewerSystems.encode pass draw

    let private drawScene (parts: StadiumFrameParts) pitchControl (picture: StadiumPicture) (pass: RenderPass) =
        let scene = parts.Scene

        let drawLayer layer =
            for draw in picture.Draws do
                if draw.Layer = layer then
                    ViewerSystems.encode pass draw

        pass.SetPipeline(scene.Pipeline)
        pass.SetBindGroup(1, scene.Shadows.ReceiverGroup)
        pass.SetBindGroup(0, scene.CameraGroup)

        for struct (layer, pipeline) in scene.SolidPipelines do
            pass.SetPipeline pipeline
            drawLayer layer

        // Procedural passes switch pipelines, so the scene pipeline is restored before the next mesh draws.
        scene.Sky.Encode(pass)
        pass.SetPipeline(scene.Pipeline)

        if picture.GrassDetail then
            scene.Grass.Encode(pass)

        // Glazing composites over turf and grass blades, which are opaque and must already be in the target.
        pass.SetPipeline(scene.BlendedPipeline)
        drawLayer BlendedLayer

        if picture.Raining then
            scene.Rain.Encode(pass)

        if pitchControl then
            parts.PitchControl.Draw(pass)
            pass.SetBindGroup(0, scene.CameraGroup)

        pass.SetPipeline(scene.Pipeline)
        drawLayer OverlayLayer

    let describe (parts: StadiumFrameParts) (key: StadiumFrameKey) =
        let shadows = parts.Scene.Shadows

        let targets =
            if key.Temporal then
                SceneTargets.createWithVelocity key.SceneWidth key.SceneHeight key.Samples
            else
                SceneTargets.create key.SceneWidth key.SceneHeight key.Samples

        let target = FrameTexture.output parts.TargetFormat key.Width key.Height
        // Redrawn only when a widget changes, so its picture outlives the frame.
        let hud = FrameTexture.Kept parts.Hud.Image
        let field = FrameTexture.Redrawn parts.PitchControl.Field

        let finalHdr, temporalPasses =
            if key.Temporal then
                let temporalW = max key.Width key.SceneWidth
                let temporalH = max key.Height key.SceneHeight
                parts.Temporal.Resolve(targets.Resolved, targets.Depth, targets.Velocity, temporalW, temporalH)
            else
                targets.Resolved, []

        FrameGraph.Create
            [ if key.Hud then
                  FramePass.encode "hud" (fun (picture: StadiumPicture) encoder -> picture.UpdateHud encoder)
                  |> FramePass.writing [ hud ]

              yield! shadows.Passes(drawCasters parts.Scene)
              parts.Scene.Turf.Pass()

              if key.PitchControl then
                  FramePass.compute "pitch control" (fun _ pass -> parts.PitchControl.Dispatch pass)
                  |> FramePass.writing [ field ]

              SceneTargets.draw "scene" targets (0.015, 0.045, 0.065) (drawScene parts key.PitchControl)
              |> FramePass.reading shadows.Received
              |> FramePass.reading parts.Scene.Turf.Received
              |> FramePass.reading (if key.PitchControl then [ field ] else [])

              yield! parts.MsaaResolve.Resolve targets
              yield! temporalPasses

              yield! parts.Output.Prepare(finalHdr, targets.Depth)

              parts.Output.Present(
                  finalHdr,
                  targets.Depth,
                  target,
                  (fun _ pass ->
                      if key.Hud then
                          parts.Hud.Draw pass)
              )
              |> FramePass.reading (if key.Hud then [ hud ] else []) ]
