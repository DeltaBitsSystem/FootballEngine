#nowarn "9" "51"

namespace FootballEngine.Client.Match3D

open Fenix.Gpu
open Fenix.Engine.Render.WebGPU
open Silk.NET.WebGPU

/// Everything one frame's encoding reads; built by the façade after the pure scene has been uploaded.
type FrameEncoding =
    {
        Encoder: GpuEncoder
        SurfaceView: nativeptr<TextureView>
        Scene: SceneResources
        Targets: RenderTargets
        Output: HdrOutputPass
        Hud: HudOverlay
        PitchControl: PitchControlPass
        ShowPitchControl: bool
        /// Off while inspecting assets, where panels would hide the subject.
        ShowHud: bool
        Draws: ResizeArray<Draw<GpuMesh>>
        ShowGrassDetail: bool
        Raining: bool
    }

/// Encodes one FramePlan entry. Pass bodies live here so the plan, not the façade, decides the frame's shape.
module FrameEncoder =
    let encode (frame: FrameEncoding) (pass: FramePass) =
        let encoder = frame.Encoder
        let scene = frame.Scene
        let all = frame.Draws

        let drawLayer (renderPass: RenderPass) layer =
            for draw in all do
                if draw.Layer = layer then
                    ViewerSystems.encode renderPass draw

        let drawShadow (renderPass: RenderPass) role =
            for draw in all do
                if draw.Shadow = role then
                    ViewerSystems.encode renderPass draw

        let shadowPass casters role =
            let renderPass = scene.Shadows.Begin(encoder, casters)

            try
                renderPass.SetBindGroup(0, scene.CameraGroup)
                drawShadow renderPass role
            finally
                renderPass.End()

        match pass with
        | ShadowPass ->
            // Static casters are rendered once; a frame draws only what moves, into a map of its own.
            if not scene.Shadows.StaticReady then
                shadowPass ShadowCasters.Static StaticCaster
                shadowPass ShadowCasters.WideStatic StaticCaster

            shadowPass ShadowCasters.Dynamic DynamicCaster
        | PitchControlPass ->
            if frame.ShowPitchControl then
                frame.PitchControl.Dispatch(encoder)
        | MainPass ->
            let color = frame.Targets.ColorAttachment(ClearColor(0.015, 0.045, 0.065, 1.0))

            let depth = ReversedDepth.clearAttachment frame.Targets StoreOp.Store

            let renderPass = encoder.BeginRenderPass(color, depth)

            try
                renderPass.SetPipeline(scene.Pipeline)
                renderPass.SetBindGroup(1, scene.Shadows.ReceiverGroup)
                renderPass.SetBindGroup(0, scene.CameraGroup)

                drawLayer renderPass SceneLayer
                renderPass.SetPipeline(scene.CutoutPipeline)
                drawLayer renderPass CutoutLayer
                // Procedural passes switch pipelines, so the scene pipeline is restored before the next mesh draws.
                scene.Sky.Encode(renderPass)
                renderPass.SetPipeline(scene.Pipeline)

                if frame.ShowGrassDetail then
                    scene.Grass.Encode(renderPass)

                // Glazing composites over turf and grass blades, which are opaque and must already be in the target.
                renderPass.SetPipeline(scene.BlendedPipeline)
                drawLayer renderPass BlendedLayer

                if frame.Raining then
                    scene.Rain.Encode(renderPass)

                if frame.ShowPitchControl then
                    frame.PitchControl.Draw(renderPass)
                    renderPass.SetBindGroup(0, scene.CameraGroup)

                renderPass.SetPipeline(scene.Pipeline)
                drawLayer renderPass OverlayLayer
            finally
                renderPass.End()
        | BloomPass -> frame.Output.EncodeBloom(encoder)
        | OutputPass ->
            let color = ColorAttachment.clear frame.SurfaceView 0.015 0.045 0.065 1.0
            let renderPass = encoder.BeginRenderPass(color, ValueNone)

            try
                frame.Output.Draw(renderPass)

                if frame.ShowHud then
                    frame.Hud.Draw(renderPass)
            finally
                renderPass.End()
