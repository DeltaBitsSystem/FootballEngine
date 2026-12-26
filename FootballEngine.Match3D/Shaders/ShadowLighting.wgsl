@group(1) @binding(0) var sunShadow: texture_depth_2d;
@group(1) @binding(1) var sunShadowSampler: sampler_comparison;
@group(1) @binding(2) var surroundShadow: texture_depth_2d;
@group(1) @binding(3) var movingShadow: texture_depth_2d;

// Mirrors DirectionalShadow.stadium.SurroundScale; the caster and the receiver must agree on it.
const SURROUND_SCALE = 2.0;
// A coarse texel spans a seat's thickness, so its receiver has to step further off the surface than on the pitch.
const SURROUND_NORMAL_OFFSET = 0.09;
const SURROUND_DEPTH_BIAS = 0.00025;
// The last metres of the pitch map fade into the surround map, so the change of resolution has no visible edge.
const PITCH_MAP_FADE_START = 0.92;

// Poisson disk: evenly spread taps give a round penumbra; the 3x3 box it replaces drew square, stepped edges.
const POISSON = array<vec2<f32>, 16>(
    vec2<f32>(-0.94201624, -0.39906216), vec2<f32>(0.94558609, -0.76890725),
    vec2<f32>(-0.09418410, -0.92938870), vec2<f32>(0.34495938, 0.29387760),
    vec2<f32>(-0.91588581, 0.45771432), vec2<f32>(-0.81544232, -0.87912464),
    vec2<f32>(-0.38277543, 0.27676845), vec2<f32>(0.97484398, 0.75648379),
    vec2<f32>(0.44323325, -0.97511554), vec2<f32>(0.53742981, -0.47373420),
    vec2<f32>(-0.26496911, -0.41893023), vec2<f32>(0.79197514, 0.19090188),
    vec2<f32>(-0.24188840, 0.99706507), vec2<f32>(-0.81409955, 0.91437590),
    vec2<f32>(0.19984126, 0.78641367), vec2<f32>(0.14383161, -0.14100790));

// The taps nearest the rim of the disk, one to each side, ask first whether a shadow's edge is near at all.
const PROBES = array<i32, 4>(1, 5, 7, 13);

// Penumbra radius in shadow texels: softens the stadium roof edge into a realistic daylight penumbra while keeping foot contact crisp.
const PCF_RADIUS_TEXELS = 3.4;

// The sun is half a degree wide: over the height of a player its edge spreads a centimetre or two, never the metres a
// roof's does.
const MOVING_PENUMBRA_METRES = 0.02;
// Below a texel and a half the filter shows the map's own steps.
const MOVING_MIN_RADIUS_TEXELS = 1.5;
const MOVING_DEPTH_BIAS_METRES = 0.006;
// A man's shadow is some two metres long and he plays inside the lines, so none gets past the boards. Only a ball
// high above them loses its speck on the stands.
const MOVING_REACH: vec2<f32> = vec2<f32>(61.0, 43.0);

// The shadows of players and ball, from the map fitted to the view.
fn movingVisibility(world: vec3<f32>, normal: vec3<f32>, rotation: mat2x2<f32>) -> f32 {
    if any(abs(world.xz) > MOVING_REACH) {
        return 1.0;
    }
    let light = camera.movingLightViewProjection;
    let resolution = vec2<f32>(textureDimensions(movingShadow));
    // Rows of an orthographic matrix are clip units per metre, so they give the size of a texel on the ground.
    let perMetre = vec3<f32>(
        length(vec3<f32>(light[0].x, light[1].x, light[2].x)),
        length(vec3<f32>(light[0].y, light[1].y, light[2].y)),
        length(vec3<f32>(light[0].z, light[1].z, light[2].z)));
    let texelMetres = 2.0 / (perMetre.xy * resolution);
    let coarse = max(texelMetres.x, texelMetres.y);
    let clip = light * vec4<f32>(world + normal * (0.003 + coarse), 1.0);
    if max(abs(clip.x), abs(clip.y)) >= 1.0 || clip.z < 0.0 || clip.z > 1.0 {
        return 1.0;
    }
    let uv = clip.xy * vec2<f32>(0.5, -0.5) + vec2<f32>(0.5);
    let depth = clip.z - (MOVING_DEPTH_BIAS_METRES + coarse) * perMetre.z;
    let radius = max(vec2<f32>(MOVING_PENUMBRA_METRES) / texelMetres, vec2<f32>(MOVING_MIN_RADIUS_TEXELS)) / resolution;
    var taps = POISSON;
    var visibility = 0.0;
    for (var i = 0; i < 8; i += 1) {
        visibility += textureSampleCompareLevel(movingShadow, sunShadowSampler, uv + rotation * taps[i] * radius, depth);
    }
    return visibility / 8.0;
}

fn shadowPcf(map: texture_depth_2d, ndc: vec2<f32>, depth: f32, rotation: mat2x2<f32>) -> f32 {
    let uv = ndc * vec2<f32>(0.5, -0.5) + vec2<f32>(0.5);
    let texel = 1.0 / vec2<f32>(textureDimensions(map));
    // A function-local copy: WGSL implementations reject runtime indexing into a module-scope const array.
    var taps = POISSON;
    var probes = PROBES;
    var visibility = 0.0;
    for (var i = 0; i < 4; i += 1) {
        let offset = rotation * taps[probes[i]] * PCF_RADIUS_TEXELS * texel;
        visibility += textureSampleCompareLevel(map, sunShadowSampler, uv + offset, depth);
    }
    // Each tap already averages four texels: when the disk's four sides agree, no edge crosses it.
    if visibility < 0.001 || visibility > 3.999 {
        return visibility * 0.25;
    }
    visibility = 0.0;
    for (var i = 0; i < 16; i += 1) {
        let offset = rotation * taps[i] * PCF_RADIUS_TEXELS * texel;
        visibility += textureSampleCompareLevel(map, sunShadowSampler, uv + offset, depth);
    }
    return visibility / 16.0;
}

// Per-position rotation turns the fixed tap pattern into fine noise that MSAA and the eye average out.
fn shadowRotation(world: vec3<f32>) -> mat2x2<f32> {
    let angle = fract(sin(dot(world.xz, vec2<f32>(12.9898, 78.233))) * 43758.5453) * 6.2831853;
    return mat2x2<f32>(cos(angle), sin(angle), -sin(angle), cos(angle));
}

// `sunlightVisibility` for the turf, whose share of the stands' shadow is already known.
fn turfVisibility(world: vec3<f32>, still: f32) -> f32 {
    let up = vec3<f32>(0.0, 1.0, 0.0);
    if camera.weather.x > 0.5 {
        return movingVisibility(world, up, shadowRotation(world)) * lampReach(world);
    }
    if still <= 0.0 {
        return 0.0;
    }
    return min(still, movingVisibility(world, up, shadowRotation(world)));
}

fn sunlightVisibility(world: vec3<f32>, normal: vec3<f32>) -> f32 {
    let rotation = shadowRotation(world);
    if camera.weather.x > 0.5 {
        // Floodlights stand above the roofs, so no stand comes between them and the grass.
        return movingVisibility(world, normal, rotation) * lampReach(world);
    }
    let still = stadiumVisibility(world, normal, rotation);
    if still <= 0.0 {
        return 0.0;
    }
    // Both hide the same sun, so the darker one wins: multiplying would draw a player's shadow inside the roof's.
    return min(still, movingVisibility(world, normal, rotation));
}

fn stadiumVisibility(world: vec3<f32>, normal: vec3<f32>, rotation: mat2x2<f32>) -> f32 {
    // Offset along the receiver normal avoids acne without detaching feet from their shadows.
    let near = camera.lightViewProjection * vec4<f32>(world + normal * 0.018, 1.0);
    if near.z < 0.0 || near.z > near.w {
        return 1.0;
    }
    let ndc = near.xyz / near.w;
    let edge = max(abs(ndc.x), abs(ndc.y));
    var pitch = 1.0;
    if edge < 1.0 {
        pitch = shadowPcf(sunShadow, ndc.xy, ndc.z - 0.000035, rotation);
        if edge <= PITCH_MAP_FADE_START {
            return pitch;
        }
    }
    let far = camera.lightViewProjection * vec4<f32>(world + normal * SURROUND_NORMAL_OFFSET, 1.0);
    let wide = far.xy / far.w / SURROUND_SCALE;
    var surround = 1.0;
    if all(abs(wide) < vec2<f32>(1.0)) {
        surround = shadowPcf(surroundShadow, wide, far.z / far.w - SURROUND_DEPTH_BIAS, rotation);
    }
    return mix(pitch, surround, smoothstep(PITCH_MAP_FADE_START, 1.0, edge));
}
