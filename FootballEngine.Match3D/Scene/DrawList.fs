namespace FootballEngine.Client.Match3D

/// How a draw feeds the sun shadow. Static casters are rendered once into the cached stadium depth, so only
/// moving geometry pays for shadow rendering every frame.
type ShadowCasting =
    | StaticCaster
    | DynamicCaster
    | NoShadow

/// Where a draw lands in the main pass. Scene geometry precedes the procedural sky and grass; overlay annotations
/// (the carrier marker) follow them so grass blades never cover a presentation marker.
type DrawLayer =
    | CrowdLayer
    | AthleteLayer
    | BallLayer
    | SceneLayer
    /// The pitch and the grass around it, after what stands on them, which hides part of their costly shading.
    | GroundLayer
    /// What an athlete wears over the body, hair above all, whose edges are cut out sample by sample. A shader that
    /// chooses its samples has to run before the depth test, so the solid layers keep their own and what is hidden there
    /// is never lit.
    | WornLayer
    /// The crowns of trees, cut out in the same way.
    | LeafLayer
    /// Glass, polycarbonate and nets: composited over the finished opaque scene without writing depth.
    | BlendedLayer
    | OverlayLayer
    /// Coarse geometry that exists only for the cached shadow map and is never drawn by the main pass.
    | ShadowOnlyLayer

/// Generic over the mesh so systems can be tested without a device. Draws keep the order they were collected in: with a
/// depth test of `nearer`, reordering equal-depth fragments would change pixels.
type Draw<'Mesh> =
    {
        Mesh: 'Mesh
        FirstIndex: uint32
        IndexCount: uint32
        /// Offsets `instance_index`, which the kit shader uses to address its instance transforms.
        FirstInstance: uint32
        InstanceCount: uint32
        Shadow: ShadowCasting
        Layer: DrawLayer
    }
