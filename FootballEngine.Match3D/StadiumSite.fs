namespace FootballEngine.Client.Match3D

open System
open System.Numerics

/// The ground a stadium stands on: pitch, run-off, plaza, the road round it and the town past that.
module StadiumSite =

    /// Rings share their corner points, so neighbours meet edge to edge and never lie on top of each other.
    let private cornerSteps = 16

    let private outline halfX halfY radius =
        [| for quarter in 0..3 do
               let sx = if quarter = 0 || quarter = 3 then 1.0 else -1.0
               let sy = if quarter < 2 then 1.0 else -1.0

               for step in 0..cornerSteps do
                   let angle = Math.PI / 2.0 * (float quarter + float step / float cornerSteps)
                   sx * (halfX - radius) + radius * Math.Cos angle, sy * (halfY - radius) + radius * Math.Sin angle |]

    /// Returns the first vertex of the scenery, which no spectator reaches and the shadow maps do not have to cover.
    let lay (mesh: StadiumMesh) (layout: StadiumLayout.Layout) =
        let concrete = mesh.Material "concrete"
        let paving = mesh.Painted("concrete", Vector3(0.62f, 0.59f, 0.55f))
        let kerb = mesh.Painted("concrete", Vector3(0.85f, 0.85f, 0.83f))
        let asphalt = mesh.Painted("concrete", Vector3(0.16f, 0.165f, 0.175f))
        let paint = mesh.Painted("concrete", Vector3(1.6f, 1.6f, 1.55f))

        let reach (offset: StadiumLayout.Stand -> float) =
            let points =
                [ for stand in layout.Stands do
                      let o = offset stand

                      for (px, py), (nx, ny) in StadiumLayout.frontFrames stand StadiumLayout.sectionStep do
                          abs (px + nx * o), abs (py + ny * o) ]

            points |> List.map fst |> List.max, points |> List.map snd |> List.max

        let frontX, frontY = reach (fun stand -> (StadiumLayout.lowTier stand).FrontOffset)
        let innerX, innerY = frontX + 1.0, frontY + 1.0
        let faceX, faceY = reach (StadiumLayout.facadeLine layout.Design)

        let halfLength, halfWidth =
            StadiumLayout.pitchLength / 2.0, StadiumLayout.pitchWidth / 2.0

        let quad material (a: float * float) b c d (tile: float) =
            let place (x, y) = Vector3(float32 x, float32 y, 0.0f)

            let uv (x: float, y: float) =
                Vector2(float32 (x / tile), float32 (y / tile))

            mesh.Quad(material, place a, place b, place c, place d, Vector3.UnitZ, [| uv a; uv b; uv c; uv d |])

        let turf surface x0 y0 x1 y1 =
            quad concrete (x0, y0) (x1, y0) (x1, y1) (x0, y1) 1.0
            mesh.MarkSurface surface

        turf StadiumSurface.TurfLight -halfLength -halfWidth halfLength halfWidth
        let runoff = StadiumSurface.TurfRunoff
        turf runoff -innerX -innerY innerX -halfWidth
        turf runoff -innerX halfWidth innerX innerY
        turf runoff -innerX -halfWidth -halfLength halfWidth
        turf runoff halfLength -halfWidth innerX halfWidth

        let ring inner outer (paintQuad: float * float -> float * float -> float * float -> float * float -> unit) =
            for (a0, a1), (b0, b1) in
                Array.zip
                    (Array.pairwise (Array.append inner [| inner[0] |]))
                    (Array.pairwise (Array.append outer [| outer[0] |])) do
                paintQuad a0 a1 b1 b0

        let paved material tile a b c d = quad material a b c d tile

        let grass a b c d =
            quad concrete a b c d 1.0
            mesh.MarkSurface runoff

        // Crowds leave through a plaza as deep as the stands are tall: a full ground needs room to wait outside.
        let tallest = layout.Stands |> List.map StadiumLayout.facadeHeight |> List.max
        let plaza = Math.Clamp(8.0 + 0.55 * tallest, 12.0, 28.0)
        let radius = 24.0

        let around distance =
            outline (faceX + distance) (faceY + distance) (radius + distance)

        let edge = outline innerX innerY 0.01
        ring edge (around plaza) (paved paving 2.0)
        ring (around plaza) (around (plaza + 0.4)) (paved kerb 2.0)
        ring (around (plaza + 0.4)) (around (plaza + 9.0)) grass
        ring (around (plaza + 9.0)) (around (plaza + 9.4)) (paved kerb 2.0)
        ring (around (plaza + 9.4)) (around (plaza + 13.0)) (paved asphalt 4.0)
        ring (around (plaza + 13.0)) (around (plaza + 13.2)) (paved paint 2.0)
        ring (around (plaza + 13.2)) (around (plaza + 16.8)) (paved asphalt 4.0)
        ring (around (plaza + 16.8)) (around (plaza + 17.2)) (paved kerb 2.0)
        let scenery = mesh.Vertices.Count
        StadiumDistrict.plant mesh layout (around (plaza + 4.7)) 11.0

        let innerX, innerY = faceX + plaza + 18.2, faceY + plaza + 18.2
        ring (around (plaza + 17.2)) (outline innerX innerY 0.01) grass
        let outerX, outerY = StadiumDistrict.raise mesh layout innerX innerY
        // High cameras see past the last street; turf to the far plane hides the sky's lower hemisphere.
        ring (outline outerX outerY 0.01) (outline 480.0 480.0 0.01) grass
        ring (outline 480.0 480.0 0.01) (outline 4000.0 4000.0 60.0) grass
        scenery
