struct GrassVertexOutput {
    @builtin(position) clip: vec4<f32>,
    @location(0) world: vec3<f32>,
    @location(1) height: f32,
    @location(2) coverage: f32,
    @location(3) bladeNormal: vec3<f32>,
    @location(4) tint: f32,
    @location(5) @interpolate(flat) root: vec2<f32>,
}

// 224 x 224 cells of 7.8 cm, six triangular blades each: ~990 blades per square metre inside an 8.5 m radius. The turf
// shader's relief already draws the sward; these are the tips that stand proud of it, break its silhouette and cover
// the edge of a sole.
const GRASS_GRID: u32 = 224u;
const GRASS_CELL: f32 = 0.078;
const GRASS_RADIUS: f32 = 8.5;
const BLADE_GLOSS: f32 = 1.6;
const BLADE_TRANSMIT: f32 = 0.16;

@vertex fn grassVs(@builtin(vertex_index) vertex: u32, @builtin(instance_index) instance: u32) -> GrassVertexOutput {
    // World-anchored cells retain blade identities when the close camera or ball moves across the pitch.
    let centre = camera.rootTransforms[22][3].xz;
    let half = i32(GRASS_GRID / 2u);
    let cell = vec2<i32>(i32(instance % GRASS_GRID), i32(instance / GRASS_GRID)) + vec2<i32>(floor(centre / GRASS_CELL)) - vec2<i32>(half);
    let blade = vertex / 3u;
    let seed = cell + vec2<i32>(i32(blade) * 71, i32(blade) * 113);
    let jitter = vec2<f32>(materialHash(seed), materialHash(seed + vec2<i32>(19, 37)));
    let root = (vec2<f32>(cell) + jitter) * GRASS_CELL;
    let angle = materialHash(seed + vec2<i32>(7, 5)) * 6.28318530718;
    let across = vec2<f32>(cos(angle), sin(angle));
    // Wet paint mats the blades it coats, so a line lies lower than the turf beside it instead of bristling.
    let matted = select(1.0, 0.45, pitchPaintDistance(root) < 0.0);
    let height = (0.016 + materialHash(seed + vec2<i32>(43, 11)) * 0.016) * matted;
    let width = 0.0032 + materialHash(seed + vec2<i32>(3, 23)) * 0.0018;
    var coordinates = array<vec2<f32>, 3>(vec2<f32>(-0.5, 0.0), vec2<f32>(0.5, 0.0), vec2<f32>(0.0, 1.0));
    let coordinate = coordinates[vertex % 3u];
    // Blades lean with their mowing band (same rule as the turf shader), so close detail and stripes agree.
    let lean = mowingLean(root);
    // Wind: a slow travelling gust plus a per-blade flutter. Short match turf barely moves; tips more than roots.
    let time = camera.position.w;
    let gust = sin(dot(root, vec2<f32>(0.21, 0.13)) - time * 1.3) * 0.5 + 0.5;
    let flutter = sin(time * (5.0 + jitter.x * 3.0) + jitter.y * 6.283) * 0.25;
    let t = coordinate.y;
    let bend = vec2<f32>((jitter.x - 0.5) * 0.010 + (gust * 0.9 + flutter) * 0.006, lean * 0.010) * t * t;
    let xz = root + across * coordinate.x * width + bend;
    var output: GrassVertexOutput;
    output.world = vec3<f32>(xz.x, 0.003 + height * t * (1.0 - 0.15 * t * t), xz.y);
    output.clip = camera.viewProjection * vec4<f32>(output.world, 1.0);
    output.height = t;
    output.coverage = 1.0 - smoothstep(GRASS_RADIUS * 0.7, GRASS_RADIUS, distance(root, centre));
    output.bladeNormal = normalize(vec3<f32>(-across.y, 0.35, across.x));
    output.root = root;
    output.tint = materialHash(seed + vec2<i32>(29, 31));
    if abs(root.x) > PITCH_HALF_LENGTH || abs(root.y) > PITCH_HALF_WIDTH || output.coverage <= 0.0 {
        output.clip = vec4<f32>(2.0, 2.0, 2.0, 1.0);
    }
    return output;
}

@fragment fn grassFs(input: GrassVertexOutput, @builtin(front_facing) front: bool) -> @location(0) vec4<f32> {
    // Pigment, paint and stripes come from the base turf so the blade field never reads as a different island.
    let footprint = max(length(dpdx(input.world)), length(dpdy(input.world)));
    let uv = input.root * vec2<f32>(1.0, -1.0) / PITCH_GRASS_TILE;
    // One blade is one plant: the tuft's own pigment, not whatever texel each of its pixels falls on.
    let tuft = textureSampleLevel(surfaceAlbedo, surfaceSampler, uv, 0, 5.0).rgb;
    let turf = turfAt(input.root);
    var base = tuft * turfClumps(input.root, footprint) * turf.tint * mix(0.80, 1.22, input.tint);
    // Older blades yellow at the tip; young ones stay saturated. Roots sit in the canopy's shade.
    base = mix(base, base * vec3<f32>(1.15, 1.08, 0.70), input.height * input.height * input.tint * 0.6);
    let normal = select(-input.bladeNormal, input.bladeNormal, front);
    base *= mix(1.0, WET_TURF_DARK, camera.weather.z);
    // Paint coats the blades too, or they draw green and black specks over every line.
    if pitchPaintDistance(input.root) < 0.0 {
        base = PAINT_PIGMENT * mix(0.80, 1.0, input.tint);
    }
    // Little light reaches the foot of a blade between its neighbours; the tip stands in the open.
    let ao = mix(0.50, 1.0, input.height);
    let visibility = turfVisibility(input.world, turf.sun);
    var radiance = shadeCanopy(base, normalize(normal * 0.22 + vec3<f32>(0.0, 1.0, 0.0)), input.world, mix(0.74, WET_TURF_ROUGHNESS, camera.weather.z), ao, visibility, 1.0);
    // A leaf is a thin waxed strip: its own tilt, not the sward's, decides where it glints, and with the sun behind it
    // the light comes through yellow-green. Paint is matte and opaque, so a coated blade does neither.
    if pitchPaintDistance(input.root) >= 0.0 {
        let light = camera.sunAndEnvironment.xyz;
        let view = normalize(camera.position.xyz - input.world);
        let sun = camera.sunRadiance.rgb * visibility;
        let leaf = normalize(input.bladeNormal + vec3<f32>(0.0, 0.55 * input.height + 0.5 * (input.tint - 0.5), 0.0));
        let half = normalize(light + view);
        let glint = pow(abs(dot(leaf, half)), 48.0) * (0.04 + 0.96 * pow(1.0 - clamp(dot(view, half), 0.0, 1.0), 5.0));
        let through = abs(dot(leaf, light)) * select(0.0, 1.0, dot(leaf, light) * dot(leaf, view) < 0.0);
        radiance += sun * input.height * (glint * BLADE_GLOSS + base * vec3<f32>(1.10, 1.20, 0.40) * through * BLADE_TRANSMIT);
    }
    // Fade by coverage and by sub-pixel size so the field dissolves into the turf texture instead of shimmering.
    let fade = input.coverage * (1.0 - smoothstep(0.012, 0.03, footprint));
    return vec4<f32>(radiance, fade);
}
