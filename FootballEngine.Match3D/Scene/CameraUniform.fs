namespace FootballEngine.Client.Match3D

open System.Numerics
open Fenix.Engine.Core

/// The camera uniform. Its WGSL struct is generated from this description, so the shader and `packCamera` cannot
/// disagree about where a member lives.
module CameraUniform =
    let layout =
        match
            Fenix.Gpu.UniformLayout.create
                "Camera"
                [ "viewProjection", Fenix.Gpu.UniformType.Mat4
                  "rootTransforms", Fenix.Gpu.UniformType.ArrayOf(Fenix.Gpu.UniformType.Mat4, SceneRoot.count)
                  "position", Fenix.Gpu.UniformType.Vec4
                  "sunAndEnvironment", Fenix.Gpu.UniformType.Vec4
                  "sunRadiance", Fenix.Gpu.UniformType.Vec4
                  "weather", Fenix.Gpu.UniformType.Vec4
                  "lightViewProjection", Fenix.Gpu.UniformType.Mat4
                  "movingLightViewProjection", Fenix.Gpu.UniformType.Mat4
                  "inverseViewProjection", Fenix.Gpu.UniformType.Mat4
                  "boardPerimeter", Fenix.Gpu.UniformType.Vec4
                  "boardFascia", Fenix.Gpu.UniformType.Vec4
                  "contacts", Fenix.Gpu.UniformType.ArrayOf(Fenix.Gpu.UniformType.Vec4, GroundContact.count)
                  "hair", Fenix.Gpu.UniformType.ArrayOf(Fenix.Gpu.UniformType.Vec4, HairSwing.count)
                  "unjitteredViewProjection", Fenix.Gpu.UniformType.Mat4
                  "prevViewProjection", Fenix.Gpu.UniformType.Mat4
                  "prevRootTransforms", Fenix.Gpu.UniformType.ArrayOf(Fenix.Gpu.UniformType.Mat4, SceneRoot.count) ]
        with
        | Ok layout -> layout
        // The description is a constant; an error here is a programming mistake caught by the first test run.
        | Error message -> invalidOp message

    let wgsl = Fenix.Gpu.UniformLayout.wgsl layout
    let viewProjection = layout.ElementOffset "viewProjection"
    let rootTransforms = layout.ElementOffset "rootTransforms"
    let position = layout.ElementOffset "position"
    let sunAndEnvironment = layout.ElementOffset "sunAndEnvironment"
    let sunRadiance = layout.ElementOffset "sunRadiance"
    let weather = layout.ElementOffset "weather"
    let lightViewProjection = layout.ElementOffset "lightViewProjection"
    let movingLightViewProjection = layout.ElementOffset "movingLightViewProjection"
    let inverseViewProjection = layout.ElementOffset "inverseViewProjection"
    let boardPerimeter = layout.ElementOffset "boardPerimeter"
    let boardFascia = layout.ElementOffset "boardFascia"
    let contacts = layout.ElementOffset "contacts"
    let hair = layout.ElementOffset "hair"
    let unjitteredViewProjection = layout.ElementOffset "unjitteredViewProjection"
    let prevViewProjection = layout.ElementOffset "prevViewProjection"
    let prevRootTransforms = layout.ElementOffset "prevRootTransforms"
    let elementCount = layout.ElementCount
    let private matrixElements = 16

    let private writeVector (target: float32[]) (offset: int) (x: float32) (y: float32) (z: float32) (w: float32) =
        target[offset] <- x
        target[offset + 1] <- y
        target[offset + 2] <- z
        target[offset + 3] <- w

    /// The w of `position` carries the wind clock; no shader reads it as a homogeneous coordinate.
    /// Packs into `data` (at least `elementCount` long), which the caller reuses every frame.
    let packCamera
        (data: float32[])
        (scene: SceneFrame)
        (previousViewProjection: Matrix4x4)
        (previousRootTransforms: Matrix4x4[])
        =
        Math.writeGpu data viewProjection scene.Camera.JitteredViewProjection

        for root = 0 to SceneRoot.count - 1 do
            Math.writeGpu data (rootTransforms + root * matrixElements) scene.RootTransforms[root]

        let eye = scene.Camera.Position
        writeVector data position eye.X eye.Y eye.Z (float32 scene.TimeSeconds)

        let sun = scene.Sun

        writeVector data sunAndEnvironment sun.Direction.X sun.Direction.Y sun.Direction.Z sun.EnvironmentIntensity

        // The shader never reads the w of sunRadiance; it is kept zero so the uniform bytes stay deterministic.
        writeVector data sunRadiance sun.Radiance.X sun.Radiance.Y sun.Radiance.Z 0.0f
        writeVector data weather sun.Night sun.Cloud sun.Wet sun.Rain
        Math.writeGpu data lightViewProjection scene.LightViewProjection
        Math.writeGpu data movingLightViewProjection scene.MovingLightViewProjection
        Math.writeGpu data inverseViewProjection scene.Camera.Inverse
        let perimeter, fascia = scene.BoardPerimeter, scene.BoardFascia
        writeVector data boardPerimeter perimeter.X perimeter.Y perimeter.Z perimeter.W
        writeVector data boardFascia fascia.X fascia.Y fascia.Z fascia.W

        for index = 0 to scene.Contacts.Length - 1 do
            let contact = scene.Contacts[index]
            writeVector data (contacts + index * 4) contact.X contact.Y contact.Z contact.W

        for index = 0 to scene.Hair.Length - 1 do
            let offset = scene.Hair[index]
            writeVector data (hair + index * 4) offset.X offset.Y offset.Z offset.W

        Math.writeGpu data unjitteredViewProjection scene.Camera.ViewProjection
        Math.writeGpu data prevViewProjection previousViewProjection

        for root = 0 to SceneRoot.count - 1 do
            Math.writeGpu data (prevRootTransforms + root * matrixElements) previousRootTransforms[root]
