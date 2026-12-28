namespace FootballEngine.Client.Match3D

open System.Numerics
open Fenix.Engine.Core

/// How finely each athlete is drawn, from how large he is in the picture.
module AthleteDetail =
    /// Out of the picture an athlete may still cast a shadow into it, so he is drawn there and nowhere else.
    let unseen = -1

    /// A place in the squad nobody holds: its root waits far under the ground.
    let absent = -2
    let private buried = -1000.0f

    /// Coarser surfaces may be off by less than half a pixel so broadcast-distance players stay crisp at 1080p.
    let private allowedPixels = 0.40f

    // Holds a man standing, stretched for a save or lying down, around a point a little below his waist.
    let private bodyCentre = 0.9f
    let private bodyRadius = 1.7f

    let choose (errors: float32[]) (camera: CameraState) (frustum: Frustum) (root: Matrix4x4) =
        let centre = root.Translation + Vector3(0.0f, bodyCentre, 0.0f)

        if centre.Y < buried then
            absent
        elif Frustum.intersectsSphere centre bodyRadius frustum then
            let nearest = Vector3.Distance(centre, camera.Position) - bodyRadius
            let distance = max nearest camera.NearPlane

            DetailLevel.pixelsPerMetre camera.PictureHeight camera.FieldOfView distance
            |> DetailLevel.choose allowedPixels errors
        else
            unseen
