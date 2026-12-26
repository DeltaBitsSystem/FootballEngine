namespace FootballEngine.Client.Match3D

open System
open System.Numerics
open Fenix.Engine.Core

/// How finely each athlete is drawn, from how large he is in the picture.
module AthleteDetail =
    /// Out of the picture an athlete may still cast a shadow into it, so he is drawn there and nowhere else.
    let unseen = -1

    /// A place in the squad nobody holds: its root waits far under the ground.
    let absent = -2
    let private buried = -1000.0f

    /// Coarser surfaces may be off by less than a pixel: a change of level then moves no edge anybody can see.
    let private allowedPixels = 0.6f

    // Holds a man standing, stretched for a save or lying down, around a point a little below his waist.
    let private bodyCentre = 0.9f
    let private bodyRadius = 1.7f

    let pixelsPerMetre (camera: CameraState) distance =
        float32 camera.PictureHeight
        / (2.0f * MathF.Tan(camera.FieldOfView * 0.5f) * max distance camera.NearPlane)

    /// The coarsest of `errors` (ascending, in metres) that stays within a pixel at this scale.
    let level (errors: float32[]) scale =
        let mutable chosen = 0

        for index in 1 .. errors.Length - 1 do
            if errors[index] * scale <= allowedPixels then
                chosen <- index

        chosen

    let choose (errors: float32[]) (camera: CameraState) (frustum: Frustum) (root: Matrix4x4) =
        let centre = root.Translation + Vector3(0.0f, bodyCentre, 0.0f)

        if centre.Y < buried then
            absent
        elif Frustum.intersectsSphere centre bodyRadius frustum then
            let nearest = Vector3.Distance(centre, camera.Position) - bodyRadius
            level errors (pixelsPerMetre camera nearest)
        else
            unseen
