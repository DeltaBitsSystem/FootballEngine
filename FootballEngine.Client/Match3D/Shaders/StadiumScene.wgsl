@group(0) @binding(0) var<uniform> camera: Camera;
@group(0) @binding(1) var<storage, read> joints: array<mat4x4<f32>>;
@group(0) @binding(2) var athleteAlbedo: texture_2d<f32>;
@group(0) @binding(3) var athleteDetail: texture_2d<f32>;
@group(0) @binding(4) var athleteSampler: sampler;
@group(0) @binding(5) var surfaceAlbedo: texture_2d_array<f32>;
@group(0) @binding(6) var surfaceNormalMap: texture_2d_array<f32>;
@group(0) @binding(7) var surfaceArm: texture_2d_array<f32>;
@group(0) @binding(8) var surfaceSampler: sampler;
@group(0) @binding(9) var environmentMap: texture_2d_array<f32>;
@group(0) @binding(10) var environmentBrdf: texture_2d<f32>;
@group(0) @binding(11) var environmentSampler: sampler;
@group(0) @binding(12) var skyMap: texture_2d<f32>;
@group(0) @binding(13) var kitAlbedo: texture_2d_array<f32>;
@group(0) @binding(14) var kitNormalMap: texture_2d_array<f32>;
@group(0) @binding(15) var kitOrm: texture_2d_array<f32>;
// Three vec4 per kit instance in layout space: (x, y, z, yaw degrees), (scale, board run), (tint, board panel).
@group(0) @binding(16) var<storage, read> kitInstances: array<vec4<f32>>;
// LED content: one layer per creative (BoardLayers), and the scoreboard's own screen.
@group(0) @binding(17) var boardStrips: texture_2d_array<f32>;
@group(0) @binding(18) var scoreboardContent: texture_2d<f32>;
const KIT_INSTANCED: u32 = 0xffffffffu;
const KIT_LED: u32 = 33u;
const RIB_FADE_START = 0.11;
const RIB_FADE_END = 0.20;
const JOINT_COUNT: u32 = CHARACTER_JOINT_COUNT;
const OFFICIAL_FIRST: u32 = OFFICIAL_FIRST_ROOT;
const OFFICIAL_COUNT: u32 = OFFICIAL_ROOT_COUNT;
const OFFICIAL_PALETTE: u32 = OFFICIAL_PALETTE_SLOT;
// Linear-space peak of the home atlas's kit colour on each tile; the official kit keeps the atlas's folds and shading
// as a ratio to it.
const HOME_JERSEY_PEAK = 0.552;
const HOME_SHORTS_PEAK = 0.0395;
// Laws of the Game: the officials wear colours apart from both teams; yellow over black is the common choice.
const OFFICIAL_SHIRT = vec3<f32>(0.79, 0.72, 0.012);
const OFFICIAL_DARK = vec3<f32>(0.012, 0.012, 0.014);

struct VertexInput {
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) color: vec4<f32>,
    @location(3) uv: vec2<f32>,
    @location(4) rootIndex: u32,
    @location(5) joints: vec4<f32>,
    @location(6) weights: vec4<f32>,
    @location(7) surface: u32,
}

struct VertexOutput {
    @builtin(position) clipPosition: vec4<f32>,
    @location(0) normal: vec3<f32>,
    @location(1) color: vec4<f32>,
    @location(2) uv: vec2<f32>,
    @location(3) world: vec3<f32>,
    @location(4) @interpolate(flat) textured: u32,
    @location(5) @interpolate(flat) surface: u32,
    // Kit material parameters ride in the joint attribute, which unskinned geometry does not use.
    @location(6) @interpolate(flat) params: vec4<f32>,
    @location(7) @interpolate(flat) tint: vec3<f32>,
    // Metres along the LED run at this screen's left edge, and that run's panel length (BoardRuns).
    @location(8) @interpolate(flat) run: vec2<f32>,
    @location(9) @interpolate(flat) official: u32,
}

// Kit pieces are authored glTF y-up; the layout places them in Blender's z-up frame exactly like the look-dev
// assembler (translate * rotate z * scale), and the renderer is y-up with layout +y mapped to -z.
fn kitRotate(b: vec3<f32>, yawDegrees: f32) -> vec3<f32> {
    let angle = radians(yawDegrees);
    let c = cos(angle);
    let s = sin(angle);
    return vec3<f32>(c * b.x - s * b.y, s * b.x + c * b.y, b.z);
}

fn kitVertex(input: VertexInput, instance: u32) -> VertexOutput {
    var output: VertexOutput;
    let base = instance * 3u;
    let place = kitInstances[base];
    let scale = kitInstances[base + 1u].xyz;
    let placed = kitRotate(vec3<f32>(input.position.x * scale.x, -input.position.z * scale.y, input.position.y * scale.z), place.w) + place.xyz;
    // Normals take the inverse scale so stretched towers and tunnels keep perpendicular shading.
    let normal = kitRotate(vec3<f32>(input.normal.x / scale.x, -input.normal.z / scale.y, input.normal.y / scale.z), place.w);
    let world = vec3<f32>(placed.x, placed.z, -placed.y);
    output.clipPosition = camera.viewProjection * vec4<f32>(world, 1.0);
    output.normal = normalize(vec3<f32>(normal.x, normal.z, -normal.y));
    output.color = input.color;
    output.uv = input.uv;
    output.world = world;
    output.textured = 0u;
    output.surface = input.surface;
    output.params = input.joints;
    output.tint = kitInstances[base + 2u].rgb;
    output.run = vec2<f32>(kitInstances[base + 1u].w, kitInstances[base + 2u].w);
    if input.surface == KIT_LED {
        // A fascia module is stretched to its chord, so its screen is that much longer in metres.
        output.params.x *= scale.x;
    }
    return output;
}

fn transformVertex(input: VertexInput, instance: u32) -> VertexOutput {
    if input.rootIndex == KIT_INSTANCED {
        return kitVertex(input, instance);
    }
    var output: VertexOutput;
    let root = input.rootIndex + instance;
    let model = camera.rootTransforms[root];
    var localPosition = vec4<f32>(input.position, 1.0);
    var localNormal = vec4<f32>(input.normal, 0.0);
    if dot(input.weights, vec4<f32>(1.0)) > 0.0 {
        // Palettes are packed: the officials' follow the players' without the fixed roots between them.
        let palette = select(root, root - OFFICIAL_FIRST + OFFICIAL_PALETTE, root >= OFFICIAL_FIRST);
        let base = palette * JOINT_COUNT;
        let skin = joints[base + u32(input.joints.x)] * input.weights.x
                 + joints[base + u32(input.joints.y)] * input.weights.y
                 + joints[base + u32(input.joints.z)] * input.weights.z
                 + joints[base + u32(input.joints.w)] * input.weights.w;
        localPosition = skin * localPosition;
        localNormal = skin * localNormal;
    }
    if root == 24u && input.position.y > 2.0 {
        // The overhead annotation must not become a giant triangle when the replay lens moves close.
        let markerScale = clamp(distance(camera.position.xyz, model[3].xyz) / 48.0, 0.12, 1.5);
        localPosition.x *= markerScale;
        localPosition.y = 2.08 + (localPosition.y - 2.08) * markerScale;
    }
    let world = model * localPosition;
    output.clipPosition = camera.viewProjection * world;
    output.normal = normalize((model * localNormal).xyz);
    output.color = input.color;
    let official = root >= OFFICIAL_FIRST && root < OFFICIAL_FIRST + OFFICIAL_COUNT;
    // Officials read the home tiles and are recoloured in the fragment stage.
    let awayKit = dot(input.weights, vec4<f32>(1.0)) > 0.0 && root >= 11u && !official;
    output.official = select(0u, 1u, official);
    output.uv = input.uv + vec2<f32>(0.0, select(0.0, 0.5, awayKit));
    output.world = world.xyz;
    output.textured = select(0u, 1u, dot(input.weights, vec4<f32>(1.0)) > 0.0);
    output.surface = input.surface;
    output.params = input.joints;
    output.tint = input.color.rgb;
    output.run = vec2<f32>(0.0);
    return output;
}

@vertex fn shadowVs(input: VertexInput, @builtin(instance_index) instance: u32) -> @builtin(position) vec4<f32> {
    let vertex = transformVertex(input, instance);
    return camera.lightViewProjection * vec4<f32>(vertex.world, 1.0);
}

@vertex fn shadowSurroundVs(input: VertexInput, @builtin(instance_index) instance: u32) -> @builtin(position) vec4<f32> {
    let clip = camera.lightViewProjection * vec4<f32>(transformVertex(input, instance).world, 1.0);
    return vec4<f32>(clip.xy / SURROUND_SCALE, clip.zw);
}

@vertex fn vs(input: VertexInput, @builtin(instance_index) instance: u32) -> VertexOutput {
    return transformVertex(input, instance);
}

fn materialHash(cell: vec2<i32>) -> f32 {
    var h = bitcast<u32>(cell.x) * 1597334677u ^ bitcast<u32>(cell.y) * 3812015801u;
    h = (h ^ (h >> 16u)) * 2246822519u;
    return f32(h & 0x00ffffffu) / 16777215.0;
}

fn materialNoise(p: vec2<f32>) -> f32 {
    let cell = vec2<i32>(floor(p));
    let f = fract(p);
    let blend = f * f * (3.0 - 2.0 * f);
    return mix(mix(materialHash(cell), materialHash(cell + vec2<i32>(1, 0)), blend.x),
               mix(materialHash(cell + vec2<i32>(0, 1)), materialHash(cell + vec2<i32>(1, 1)), blend.x), blend.y);
}

// Daylight LED radiance relative to the sun's 3.2: bright enough to read as lit panels, not as lamps.
const LED_RADIANCE: f32 = 1.6;
// Screen channels, authored per screen in kit.json (BoardChannel).
const BOARD_FASCIA: f32 = 1.0;
const BOARD_SCOREBOARD: f32 = 2.0;
// The fascia's bezel in metres; kit_pieces runs the quad's v this far past the screen.
const LED_FASCIA_BEZEL: f32 = 0.025;
// Cabinets butt together; the dark joint is drawn as covered area because 6 mm of geometry shimmers.
const LED_SEAM_HALF: f32 = 0.003;
// Gaps between emitters keep some of the mask's scattered light, so a diode never needs over twice the radiance.
const LED_GAP_LIGHT: f32 = 0.35;
// Mean of the emitter pattern over one diode cell; dividing by it keeps brightness constant as the grid fades.
const LED_CELL_MEAN: f32 = 0.64;

// Fraction of the pixel footprint covered by a seam of half width `halfWidth` at signed distance `offset`.
fn seamCoverage(offset: f32, footprint: f32, halfWidth: f32) -> f32 {
    let width = max(footprint, 0.00001);
    return max(min(offset + 0.5 * width, halfWidth) - max(offset - 0.5 * width, -halfWidth), 0.0) / width;
}

// Round emitters in a dark mask, at the coordinate in diodes. `fade` is zero once a pixel spans over half a pitch,
// where the pattern would moire and only its average (one) is correct.
fn diodeMask(diodes: vec2<f32>, fade: f32) -> f32 {
    let cell = fract(diodes) - vec2<f32>(0.5);
    let emitter = mix(LED_GAP_LIGHT, 1.0, 1.0 - smoothstep(0.275, 0.475, length(cell)));
    return mix(1.0, emitter / LED_CELL_MEAN, fade);
}

// Each texel is one diode. Near the lens a pixel shows its diode's single colour; further away the mip chain
// averages the artwork, so nothing is thresholded per pixel.
fn ledScreen(input: VertexOutput, normal: vec3<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> vec3<f32> {
    let size = input.params.xy;
    let channel = input.params.w;
    let scoreboard = channel > BOARD_SCOREBOARD - 0.5;
    // The quad's u runs to the viewer's left, so the screen's own u is flipped.
    var coord = vec2<f32>(1.0 - input.uv.x, input.uv.y);
    var dx = vec2<f32>(-duvdx.x, duvdx.y);
    var dy = vec2<f32>(-duvdy.x, duvdy.y);
    var dimensions = vec2<f32>(textureDimensions(scoreboardContent));
    var diodes = coord * dimensions;
    var layer = 0;
    var lit = 1.0;
    if !scoreboard {
        let perimeterState = camera.boardPerimeter;
        let state = select(perimeterState, camera.boardFascia, channel > BOARD_FASCIA - 0.5);
        dimensions = vec2<f32>(textureDimensions(boardStrips));
        // The screen's height sets the creative's length, so a shallow fascia shows it smaller, never stretched.
        let creative = size.y * dimensions.x / dimensions.y;
        let panel = max(input.run.y, 0.001);
        let metres = input.run.x + coord.x * size.x;
        dx.x = dx.x * size.x / creative;
        dy.x = dy.x * size.x / creative;
        // Each panel's creative slides left and the next one follows it in from the panel's right.
        let at = fract(metres / panel);
        let sliding = at >= 1.0 - state.z;
        layer = i32(select(state.x, state.y, sliding) + 0.5);
        let centred = 0.5 + (fract(at + state.z) - 0.5) * panel / creative;
        diodes = vec2<f32>(centred * dimensions.x, coord.y * dimensions.y);
        // A panel longer than its creative continues that creative's plain edge.
        coord.x = clamp(centred, 0.5 / dimensions.x, 1.0 - 0.5 / dimensions.x);
        let footprint = (abs(duvdx.x) + abs(duvdy.x)) * size.x;
        let edge = min(input.uv.x, 1.0 - input.uv.x) * size.x;
        lit = 1.0 - clamp(seamCoverage(edge, footprint, LED_SEAM_HALF), 0.0, 1.0);
        // The fascia's v runs past 0..1 for its bezel, shaded by width: a rail that thin breaks into dashes.
        // Measured against the pixel's height on the screen, so a screen seen end-on keeps a sharp edge.
        let rise = max(abs(duvdx.y) + abs(duvdy.y), 0.00001);
        let inside = min(input.uv.y, 1.0 - input.uv.y);
        if channel > BOARD_FASCIA - 0.5 {
            let pixels = LED_FASCIA_BEZEL / size.y / rise;
            // How dark the band gets follows its projected width alone. Following where a pixel's row falls on it
            // breaks a band one or two pixels high into dashes.
            let strength = smoothstep(1.0, 2.5, pixels);
            // So it runs from past the quad, whose edge MSAA resolves, until it is two pixels high.
            let reach = max(2.0 - pixels, 0.0);
            let covered = clamp(reach + 0.5 - inside / rise, 0.0, 1.0);
            // Light is scaled before the tonemap, so shade that should look linear needs the display's curve.
            lit *= pow(1.0 - strength * covered, 2.2);
        }
        coord.y = clamp(coord.y, 0.5 / dimensions.y, 1.0 - 0.5 / dimensions.y);
    }
    let perPixel = (abs(dx) + abs(dy)) * dimensions;
    let fade = 1.0 - smoothstep(0.25, 0.6, max(perPixel.x, perPixel.y));
    let at = mix(coord, (floor(coord * dimensions) + vec2<f32>(0.5)) / dimensions, fade);
    var colour: vec3<f32>;
    if scoreboard {
        colour = textureSampleGrad(scoreboardContent, surfaceSampler, at, dx, dy).rgb;
    } else {
        colour = textureSampleGrad(boardStrips, surfaceSampler, at, layer, dx, dy).rgb;
    }
    // LED packages throw most light forward: panels seen along their face fall to under half brightness.
    let facing = abs(dot(normal, normalize(camera.position.xyz - input.world)));
    let angular = mix(0.45, 1.0, smoothstep(0.0, 0.5, facing));
    return colour * diodeMask(diodes, fade) * lit * angular * LED_RADIANCE;
}

struct KitShading {
    colour: vec3<f32>,
    alpha: f32,
}

fn shadeKit(input: VertexOutput, geometricNormal: vec3<f32>, dpdxWorld: vec3<f32>, dpdyWorld: vec3<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> KitShading {
    // Sheets, nets and flags are seen from both sides; lighting the back face with the front normal turns roof
    // undersides into glowing ceilings.
    let toEye = camera.position.xyz - input.world;
    let normal = select(geometricNormal, -geometricNormal, dot(geometricNormal, toEye) < 0.0);
    let tint = select(input.color.rgb, input.tint, input.params.z > 0.5);
    var base = tint;
    var shadingNormal = normal;
    var roughness = 0.85;
    var metallic = 0.0;
    var ao = 1.0;
    var alpha = input.color.a;
    var emitted = vec3<f32>(0.0);
    if input.surface < 32u {
        let layer = i32(input.surface - 16u);
        let albedo = textureSampleGrad(kitAlbedo, surfaceSampler, input.uv, layer, duvdx, duvdy);
        let detail = textureSampleGrad(kitNormalMap, surfaceSampler, input.uv, layer, duvdx, duvdy).rgb * 2.0 - 1.0;
        let orm = textureSampleGrad(kitOrm, surfaceSampler, input.uv, layer, duvdx, duvdy).rgb;
        // Mips of a square rib wave still beat against the pixel grid; regular relief has to be flat by the
        // time a rib is five pixels wide. params.x carries ribs per uv unit and is zero on irregular surfaces.
        let ribsPerPixel = (abs(duvdx.x) + abs(duvdy.x)) * input.params.x;
        let relief = mix(detail, vec3<f32>(0.0, 0.0, 1.0), smoothstep(RIB_FADE_START, RIB_FADE_END, ribsPerPixel));
        let perpendicularX = cross(dpdyWorld, normal);
        let perpendicularY = cross(normal, dpdxWorld);
        let tangent = perpendicularX * duvdx.x + perpendicularY * duvdy.x;
        let bitangent = perpendicularX * duvdx.y + perpendicularY * duvdy.y;
        let scale = inverseSqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 0.00000001));
        shadingNormal = normalize(tangent * scale * relief.x + bitangent * scale * relief.y + normal * relief.z);
        if input.params.w > 0.5 {
            // The net texture is a coverage mask in red; mips average it, so distant mesh fades instead of aliasing.
            alpha = albedo.r;
            base = tint * 0.9;
        } else {
            base = albedo.rgb * tint;
        }
        ao = orm.r;
        roughness = clamp(orm.g, 0.05, 1.0);
        metallic = orm.b;
    } else if input.surface == 32u {
        roughness = input.params.x;
        metallic = input.params.y;
    } else {
        roughness = input.params.z;
        emitted = ledScreen(input, normal, duvdx, duvdy);
    }
    let lit = shadeMaterial(base, shadingNormal, input.world, roughness, metallic, ao, sunlightVisibility(input.world, normal), IN_BOWL) + emitted;
    return KitShading(lit, alpha);
}

// Only the kit colour is replaced: white trim, skin and boots keep the atlas, and the kit's folds survive as the
// ratio of each texel's peak to the tile's kit peak.
fn officialKit(albedo: vec3<f32>, material: u32) -> vec3<f32> {
    let peak = max(albedo.r, max(albedo.g, albedo.b));
    let chroma = peak - min(albedo.r, min(albedo.g, albedo.b));
    let kit = smoothstep(0.3, 0.5, chroma / max(peak, 0.0001));
    if material == ATHLETE_JERSEY {
        return mix(albedo, OFFICIAL_SHIRT * clamp(peak / HOME_JERSEY_PEAK, 0.4, 1.3), kit);
    }
    if material == ATHLETE_SOCKS {
        return mix(albedo, OFFICIAL_DARK * clamp(peak / HOME_JERSEY_PEAK, 0.4, 1.3), kit);
    }
    if material == ATHLETE_SHORTS {
        return mix(albedo, OFFICIAL_DARK * clamp(peak / HOME_SHORTS_PEAK, 0.4, 1.3), kit);
    }
    return albedo;
}

fn sceneColour(input: VertexOutput) -> vec4<f32> {
    let normal = normalize(input.normal);
    let dpdxWorld = dpdx(input.world);
    let dpdyWorld = dpdy(input.world);
    let duvdx = dpdx(input.uv);
    let duvdy = dpdy(input.uv);
    if input.textured != 0u {
        var albedo = textureSampleGrad(athleteAlbedo, athleteSampler, input.uv, duvdx, duvdy);
        if input.official != 0u {
            albedo = vec4<f32>(officialKit(albedo.rgb, input.surface), albedo.a);
        }
        let detail = textureSampleGrad(athleteDetail, athleteSampler, input.uv, duvdx, duvdy);
        // The differential tangent frame follows the deformed mesh without importing a second skinning palette.
        let perpendicularX = cross(dpdyWorld, normal);
        let perpendicularY = cross(normal, dpdxWorld);
        let tangent = perpendicularX * duvdx.x + perpendicularY * duvdy.x;
        let bitangent = perpendicularX * duvdx.y + perpendicularY * duvdy.y;
        let inverseScale = inverseSqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 0.00000001));
        let mapped = detail.rgb * 2.0 - 1.0;
        let surfaceNormal = normalize(tangent * inverseScale * mapped.x + bitangent * inverseScale * mapped.y + normal * mapped.z);
        let roughness = clamp(detail.a, 0.18, 1.0);
        let litAthlete = shadeAthlete(albedo.rgb, surfaceNormal, normal, input.world, roughness, input.surface);
        return vec4<f32>(litAthlete, albedo.a);
    }
    if input.surface >= 16u {
        let kit = shadeKit(input, normal, dpdxWorld, dpdyWorld, duvdx, duvdy);
        // A lit screen makes its own light. Alpha over one tells the output pass that contact shade cannot dim it.
        return vec4<f32>(kit.colour, select(1.0, 2.0, input.surface == KIT_LED));
    }
    if input.surface == 7u {
        return vec4<f32>(shadeMatchBall(input.uv, normal, input.world), 1.0);
    }
    if input.surface != 0u {
        return vec4<f32>(shadePitch(input.world, input.surface, dpdxWorld, dpdyWorld), input.color.a);
    }
    return vec4<f32>(shadeMaterial(input.color.rgb, normal, input.world, 0.85, 0.0, 1.0, sunlightVisibility(input.world, normal), OPEN_AIR), input.color.a);
}

struct SceneFragment {
    @location(0) colour: vec4<f32>,
    @builtin(sample_mask) coverage: u32,
}

// Hair alpha becomes MSAA coverage inside the opaque pass: strands and a soft hairline keep correct depth without
// sorting or a separate blended layer. A 2x2 ordered dither spreads four samples into sixteen levels, and the
// covered samples rotate per pixel so neighbouring pixels do not drop the same sample positions.
fn hairCoverage(alpha: f32, pixel: vec2<f32>) -> u32 {
    let cell = (u32(pixel.x) & 1u) + 2u * (u32(pixel.y) & 1u);
    var dither = array<f32, 4>(0.125, 0.625, 0.875, 0.375);
    let samples = u32(clamp(floor(alpha * 4.0 + dither[cell]), 0.0, 4.0));
    let filled = (1u << samples) - 1u;
    return ((filled << cell) | (filled >> (4u - cell))) & 15u;
}

@fragment fn fs(input: VertexOutput) -> SceneFragment {
    let colour = sceneColour(input);
    var coverage = 0xffffffffu;
    if input.textured != 0u && input.surface == ATHLETE_HAIR {
        coverage = hairCoverage(colour.a, input.clipPosition.xy);
    }
    return SceneFragment(colour, coverage);
}

// Blended kit geometry outputs premultiplied colour so glass keeps its tint while letting the scene through.
@fragment fn fsBlended(input: VertexOutput) -> @location(0) vec4<f32> {
    let normal = normalize(input.normal);
    let kit = shadeKit(input, normal, dpdx(input.world), dpdy(input.world), dpdx(input.uv), dpdy(input.uv));
    return vec4<f32>(kit.colour * kit.alpha, kit.alpha);
}
