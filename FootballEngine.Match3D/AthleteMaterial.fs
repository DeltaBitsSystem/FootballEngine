namespace FootballEngine.Client.Match3D

open System.Numerics

type AthleteMaterial =
    | Jersey = 16
    | Shorts = 17
    | Socks = 18
    | Skin = 19
    | Hair = 20
    | Boots = 21
    | Trim = 22
    | Eyes = 23

module AthleteMaterial =
    let atlasMaterials =
        [| "jersey"; "shorts"; "socks"; "skin"; "hair"; "boots"; "trim"; "eyes" |]

    /// The shading material of each of the sixteen atlas tiles, row by row, as the pack's manifest lists them
    /// ("none" holds no geometry: the shirt numerals). The upper row pair keeps the material order; the lower adds the
    /// face, the hair styles, the long sleeves, the arms and the legs.
    let tileMaterials =
        [| "jersey"
           "shorts"
           "socks"
           "skin"
           "hair"
           "boots"
           "trim"
           "eyes"
           "skin"
           "hair"
           "hair"
           "hair"
           "jersey"
           "skin"
           "skin"
           "none" |]

    // Identity comes from the authored tile containing the triangle, never from kit or skin colours.
    let ofTriangle (a: Vector2) (b: Vector2) (c: Vector2) : AthleteMaterial voption =
        let centre = (a + b + c) / 3.0f
        let column = min 3 (max 0 (int (centre.X * 4.0f)))
        let row = min 3 (max 0 (int (centre.Y * 4.0f)))

        match Array.tryFindIndex ((=) tileMaterials[row * 4 + column]) atlasMaterials with
        | Some index -> ValueSome(enum<AthleteMaterial> (16 + index))
        | None -> ValueNone

    /// What a garment covers is drawn this much farther from the camera than it is, in metres, so it loses to the cloth
    /// even where a pose brings it out. More than this and the far wall of a sleeve would hide the arm inside it.
    let tuckDepth = 0.03f

    /// It is also drawn this much under its own surface, in metres: seen edge on, no depth hides a bulge past the cloth.
    let tuckSink = 0.006f

    let shaderConstants =
        [ AthleteMaterial.Jersey, "ATHLETE_JERSEY"
          AthleteMaterial.Shorts, "ATHLETE_SHORTS"
          AthleteMaterial.Socks, "ATHLETE_SOCKS"
          AthleteMaterial.Skin, "ATHLETE_SKIN"
          AthleteMaterial.Hair, "ATHLETE_HAIR"
          AthleteMaterial.Boots, "ATHLETE_BOOTS"
          AthleteMaterial.Trim, "ATHLETE_TRIM"
          AthleteMaterial.Eyes, "ATHLETE_EYES" ]
        |> List.map (fun (material, name) -> $"const {name}: u32 = {uint32 material}u;\n")
        |> String.concat ""
        |> fun materials -> $"{materials}const TUCK_DEPTH: f32 = {tuckDepth};\nconst TUCK_SINK: f32 = {tuckSink};\n"
