namespace FootballEngine.Client.Match3D

open System.Numerics

/// A photographed or painted surface of the stadium: one layer of the kit's texture arrays.
type KitLayer =
    {
        /// The name of its material, and of its file in StadiumKit/Materials.
        Id: string
        /// How much wall or floor one tile covers.
        Metres: float32
        /// The mean colour in linear light. The shader divides the texture by its own mean, so the photograph gives only
        /// the grain and this the colour, which a tint multiplies.
        Tone: Vector3
        /// How much weather lightens and darkens it across a stand, over 1.
        Wear: float32
        /// Regular ribs per tile. Their relief fades before they get as thin as the pixels and beat against them.
        Ribs: float32
        /// It has no pattern, so stretches of it can come from another place of the photograph and its tile never shows.
        IsLoose: bool
        /// Rain leaves its marks down a wall of it.
        IsStained: bool
    }

module KitLayers =
    let private layer id metres (tone: struct (float32 * float32 * float32)) =
        let struct (r, g, b) = tone

        { Id = id
          Metres = metres
          Tone = Vector3(r, g, b)
          Wear = 0.15f
          Ribs = 0.0f
          IsLoose = false
          IsStained = false }

    let private loose layer = { layer with IsLoose = true }
    let private stained layer = { layer with IsStained = true }

    /// In the order of the texture arrays.
    let all =
        [| layer "concrete" 2.71f (0.42f, 0.41f, 0.385f) |> loose |> stained
           layer "concrete_aged" 2.0f (0.36f, 0.35f, 0.325f) |> loose |> stained
           layer "concrete_floor" 3.0f (0.40f, 0.39f, 0.365f) |> loose
           layer "galvanized" 1.0f (0.62f, 0.63f, 0.64f)
           layer "net_mask" 0.48f (1.0f, 1.0f, 1.0f)
           { layer "painted_steel" 1.0f (0.784f, 0.784f, 0.784f) with
               Wear = 0.055f }
           { layer "roof_sheet" 2.0f (0.73f, 0.747f, 0.764f) with
               Ribs = 12.0f }
           layer "rubber_floor" 2.0f (0.05f, 0.052f, 0.057f)
           layer "seat_plastic" 0.5f (0.88f, 0.88f, 0.88f)
           layer "brick_red" 1.4f (0.285f, 0.135f, 0.085f) |> stained
           layer "brick_buff" 2.0f (0.38f, 0.28f, 0.18f) |> stained
           layer "brick_umber" 1.2f (0.165f, 0.10f, 0.072f) |> stained
           layer "render" 2.0f (0.42f, 0.39f, 0.335f) |> loose |> stained
           layer "asphalt" 4.04f (0.095f, 0.097f, 0.10f) |> loose
           layer "paving" 1.8f (0.30f, 0.28f, 0.25f)
           layer "slate" 1.5f (0.11f, 0.115f, 0.125f)
           layer "clay_tile" 2.0f (0.24f, 0.145f, 0.095f)
           layer "gravel" 2.0f (0.27f, 0.26f, 0.24f) |> loose
           layer "bark" 2.15f (0.14f, 0.11f, 0.085f) |]

    let tryIndex (id: string) =
        all |> Array.tryFindIndex (fun layer -> layer.Id = id)

    /// The table as the scene shader reads it.
    let shaderConstants =
        let table name row =
            let rows =
                all
                |> Array.map (fun layer ->
                    let struct (x: float32, y: float32, z: float32, w: float32) = row layer
                    $"    vec4<f32>({x:F4}, {y:F4}, {z:F4}, {w:F4}),\n")
                |> System.String.Concat

            $"const {name} = array<vec4<f32>, {all.Length}>(\n{rows});\n"

        let flag value = if value then 1.0f else 0.0f

        let numbers =
            all
            |> Array.mapi (fun index layer -> $"const KIT_{layer.Id.ToUpperInvariant()}: i32 = {index};\n")
            |> System.String.Concat

        System.FormattableString.Invariant $"const KIT_TEXTURED: u32 = {uint32 StadiumSurface.KitTextured}u;\n"
        + numbers
        + table "KIT_TONES" (fun layer -> struct (layer.Tone.X, layer.Tone.Y, layer.Tone.Z, layer.Wear))
        + table "KIT_TRAITS" (fun layer -> struct (layer.Metres, layer.Ribs, flag layer.IsLoose, flag layer.IsStained))
