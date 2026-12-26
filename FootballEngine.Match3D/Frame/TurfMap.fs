namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Gpu
open Fenix.Engine.Render.WebGPU

/// Two textures over the ground with everything about the turf that no frame changes (TurfMap.wgsl). The first frame
/// draws them, and the first after the light has moved draws them again.
[<Sealed>]
type TurfMap(gpu: GpuDevice, shader: GpuShader, camera: GpuBuffer, shadows: DirectionalShadowPass) =
    /// Metres from the centre: the pitch, its surround and the first of the stands.
    static let half = Vector2(62.0f, 44.0f)
    // Six centimetres a texel, half the finest pattern in them.
    static let width = 2048
    static let height = 1456
    static let format = TextureFormat.RGBA8Unorm

    let owner = new GpuOwner()

    let texture name =
        owner.Own(
            gpu.CreateTexture(
                TextureSpec.create
                    name
                    width
                    height
                    format
                    (TextureUsage.RenderAttachment ||| TextureUsage.TextureBinding)
            )
        )

    let look = texture "turf look"
    let wear = texture "turf wear"

    let layout =
        owner.Own(gpu.CreateBindGroupLayout("turf map", [| BindGroupLayouts.uniform 0u ShaderStage.Fragment 0UL |]))

    let group =
        owner.Own(gpu.CreateBindGroup("turf map", layout, [| BindGroups.buffer 0u camera |]))

    let pipeline =
        let layout =
            owner.Own(gpu.CreatePipelineLayout("turf map", [| layout; shadows.ReceiverLayout |]))

        let spec =
            RenderPipelineSpec.create "turf map" layout shader "turfMapVs" "turfMapFs" format

        let target = ColorTargetSpec.opaque format

        owner.Own(
            gpu.CreateRenderPipeline
                { spec with
                    Fragment =
                        Some
                            { Entry = "turfMapFs"
                              Targets = [| target; target |] } }
        )

    let mutable drawn = false

    static member ShaderConstants =
        ShaderLibrary.constants [ "TURF_MAP_HALF_LENGTH", Float half.X; "TURF_MAP_HALF_WIDTH", Float half.Y ]

    member _.Look = look
    member _.Wear = wear

    /// What a pass that draws the ground reads.
    member _.Received = [ FrameTexture.Kept look; FrameTexture.Kept wear ]

    /// Has the maps drawn again, because the stands' shadow moved.
    member _.Invalidate() = drawn <- false

    member _.Pass<'Frame>() : FramePass<'Frame> =
        FramePass.draw
            "turf map"
            [ FrameColor.clear (FrameTexture.Kept look) 0.0 0.0 0.0 0.0
              FrameColor.clear (FrameTexture.Kept wear) 0.0 0.0 0.0 0.0 ]
            None
            (fun _ pass ->
                pass.SetPipeline pipeline
                pass.SetBindGroup(0, group)
                pass.SetBindGroup(1, shadows.ReceiverGroup)
                pass.Draw 3
                drawn <- true)
        |> FramePass.reading shadows.Received
        |> FramePass.onlyWhen (fun _ -> not drawn)

    interface IDisposable with
        member _.Dispose() = (owner :> IDisposable).Dispose()
