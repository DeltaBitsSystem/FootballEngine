namespace FootballEngine.Client.Match3D

open System.Numerics
open Fenix.Engine.Core

/// Offsets are float32 element indices into the camera uniform. They mirror `struct Camera` in
/// Shaders/CameraUniform.wgsl; a test parses that struct, so moving a field on either side breaks the build.
module UniformLayout =
    let matrixElements = 16
    let vectorElements = 4
    let viewProjection = 0
    let rootTransforms = viewProjection + matrixElements
    let position = rootTransforms + SceneRoot.count * matrixElements
    let sunAndEnvironment = position + vectorElements
    let sunRadiance = sunAndEnvironment + vectorElements
    let lightViewProjection = sunRadiance + vectorElements
    let inverseViewProjection = lightViewProjection + matrixElements
    let boardPerimeter = inverseViewProjection + matrixElements
    let boardFascia = boardPerimeter + vectorElements
    let elementCount = boardFascia + vectorElements

    let private writeVector (target: float32[]) (offset: int) (x: float32) (y: float32) (z: float32) (w: float32) =
        target[offset] <- x
        target[offset + 1] <- y
        target[offset + 2] <- z
        target[offset + 3] <- w

    /// The w of `position` carries the wind clock; no shader reads it as a homogeneous coordinate.
    /// Packs into `data` (at least `elementCount` long), which the caller reuses every frame.
    let packCamera (data: float32[]) (scene: SceneFrame) =
        Math.writeGpu data viewProjection scene.Camera.ViewProjection

        for root = 0 to SceneRoot.count - 1 do
            Math.writeGpu data (rootTransforms + root * matrixElements) scene.RootTransforms[root]

        let eye = scene.Camera.Position
        writeVector data position eye.X eye.Y eye.Z (float32 scene.TimeSeconds)

        let sun = scene.Sun

        writeVector data sunAndEnvironment sun.Direction.X sun.Direction.Y sun.Direction.Z sun.EnvironmentIntensity

        // The shader never reads the w of sunRadiance; it is kept zero so the uniform bytes stay deterministic.
        writeVector data sunRadiance sun.Radiance.X sun.Radiance.Y sun.Radiance.Z 0.0f
        Math.writeGpu data lightViewProjection scene.LightViewProjection
        Math.writeGpu data inverseViewProjection scene.Camera.Inverse
        let perimeter, fascia = scene.BoardPerimeter, scene.BoardFascia
        writeVector data boardPerimeter perimeter.X perimeter.Y perimeter.Z perimeter.W
        writeVector data boardFascia fascia.X fascia.Y fascia.Z fascia.W
