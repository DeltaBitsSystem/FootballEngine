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
    /// ("none" tiles hold no geometry: two spare tiles and the shirt numerals). The upper row pair keeps the material
    /// order; the lower adds the face, the hair styles and the long sleeves.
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
           "none"
           "none"
           "none" |]

    // Identity comes from the authored tile containing the triangle, never from kit or skin colours.
    let ofTriangle (a: Vector2) (b: Vector2) (c: Vector2) : AthleteMaterial voption =
        let centre = (a + b + c) / 3.0f
        let column = min 3 (max 0 (int (centre.X * 4.0f)))
        let row = min 3 (max 0 (int (centre.Y * 4.0f)))

        match Array.tryFindIndex ((=) tileMaterials[row * 4 + column]) atlasMaterials with
        | Some index -> ValueSome(enum<AthleteMaterial> (16 + index))
        | None -> ValueNone

    /// The material sits in the low byte of a vertex's surface word; the bits above it are flags.
    [<Literal>]
    let MaterialBits = 8

    /// Cloth whose normal faces the body: the inside of a hem, collar or cuff. Build moves it against its normal, so
    /// the inner layer of a garment follows the outer one instead of crossing it on a slim player.
    [<Literal>]
    let InwardFace = 256u

    let surface (material: AthleteMaterial) (inward: bool) =
        uint32 material ||| (if inward then InwardFace else 0u)

    let isCloth (material: AthleteMaterial) =
        material = AthleteMaterial.Jersey
        || material = AthleteMaterial.Shorts
        || material = AthleteMaterial.Socks
        || material = AthleteMaterial.Trim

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
