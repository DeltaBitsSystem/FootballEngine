#import AthleteConstants
#import AthleteColour

struct Sitting {
    viewProjection: mat4x4<f32>,
    eye: vec4<f32>,
    skin: vec4<f32>,
    // w of hair: the beard's threshold; of flush: its shadow.
    hair: vec4<f32>,
    flush: vec4<f32>,
    // Beard edge, beard cover, brow strength.
    rules: vec4<f32>,
    shirt: vec4<f32>,
    trim: vec4<f32>,
    // The chin, in the same space as the vertices: the neck below it sits in the head's own shade.
    chin: vec4<f32>,
};

@group(0) @binding(0) var<uniform> sitting: Sitting;
@group(0) @binding(1) var albedoAtlas: texture_2d<f32>;
@group(0) @binding(2) var detailAtlas: texture_2d<f32>;
@group(0) @binding(3) var atlasSampler: sampler;

struct PortraitVertex {
    @builtin(position) clip: vec4<f32>,
    @location(0) world: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) uv: vec2<f32>,
    @location(3) @interpolate(flat) surface: u32,
};

fn unfolded(packed: vec2<f32>) -> vec3<f32> {
    let height = 1.0 - abs(packed.x) - abs(packed.y);
    let fold = max(-height, 0.0);
    return normalize(vec3<f32>(packed - select(vec2<f32>(-fold), vec2<f32>(fold), packed >= vec2<f32>(0.0)), height));
}

@vertex fn portraitVs(@location(0) position: vec3<f32>, @location(1) normal: u32, @location(2) uv: vec2<f32>, @location(3) surface: u32) -> PortraitVertex {
    var output: PortraitVertex;
    output.clip = sitting.viewProjection * vec4<f32>(position, 1.0);
    output.world = position;
    output.normal = unfolded(unpack2x16snorm(normal));
    output.uv = uv;
    output.surface = surface;
    return output;
}

// A photographer's room: a warm window high on one side, its bounce on the other, and a lamp behind that draws the
// outline of dark hair against a dark page.
const KEY = vec3<f32>(-0.48, 0.52, 0.71);
// Where a sitter's eyes find the window: nearer the lens than its light falls from, or the lid would hide it.
const EYE_WINDOW = vec3<f32>(-0.137, 0.183, 0.973);
const KEY_LIGHT = vec3<f32>(1.22, 1.14, 1.04);
const FILL = vec3<f32>(0.80, 0.10, 0.59);
const FILL_LIGHT = vec3<f32>(0.10, 0.12, 0.15);
const RIM = vec3<f32>(0.62, 0.42, -0.66);
const RIM_LIGHT = vec3<f32>(0.55, 0.62, 0.72);
const ROOM_ABOVE = vec3<f32>(0.21, 0.23, 0.27);
const ROOM_BELOW = vec3<f32>(0.08, 0.07, 0.065);

fn lambert(normal: vec3<f32>, light: vec3<f32>, wrap: vec3<f32>) -> vec3<f32> {
    return clamp((vec3<f32>(dot(normal, normalize(light))) + wrap) / (1.0 + wrap), vec3<f32>(0.0), vec3<f32>(1.0));
}

fn glint(normal: vec3<f32>, view: vec3<f32>, light: vec3<f32>, roughness: f32) -> f32 {
    let half = normalize(view + normalize(light));
    let power = 2.0 / pow(max(roughness, 0.2), 4.0);
    return pow(max(dot(normal, half), 0.0), power) * (power + 8.0) / 25.0 * max(dot(normal, normalize(light)), 0.0);
}

struct PortraitPixel {
    @location(0) colour: vec4<f32>,
    @builtin(sample_mask) mask: u32,
};

@fragment fn portraitFs(input: PortraitVertex, @builtin(front_facing) front: bool) -> PortraitPixel {
    let dx = dpdx(input.uv);
    let dy = dpdy(input.uv);
    let across = dpdx(input.world);
    let down = dpdy(input.world);
    let texel = textureSampleGrad(albedoAtlas, atlasSampler, input.uv, dx, dy);
    let detail = textureSampleGrad(detailAtlas, atlasSampler, input.uv, dx, dy);
    var normal = normalize(input.normal);
    let relief = detail.rgb * 2.0 - 1.0;
    let px = cross(down, normal);
    let py = cross(normal, across);
    let tangent = px * dx.x + py * dy.x;
    let bitangent = px * dx.y + py * dy.y;
    let scale = inverseSqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 1e-30));
    normal = normalize(tangent * scale * relief.x + bitangent * scale * relief.y + normal * relief.z);
    let view = normalize(sitting.eye.xyz - input.world);
    if dot(normal, view) < 0.0 && !front {
        normal = -normal;
    }

    var base = texel.rgb;
    var wrap = vec3<f32>(0.0);
    var shine = 0.0;
    var samples = 0xFu;
    var catching = 0.0;
    var rimTint = vec3<f32>(1.0);
    if input.surface == ATHLETE_SKIN {
        let who = Complexion(sitting.skin.rgb, sitting.hair.rgb, sitting.flush.rgb, sitting.hair.w, sitting.rules.x,
            sitting.flush.w, sitting.rules.y, sitting.rules.z);
        base = skinColour(texel, who);
        // Light that enters skin beside the shadow's edge comes out warm red-orange.
        wrap = vec3<f32>(0.38, 0.19, 0.11);
        // Scale specular gently with skin luminance so dark foreheads show natural warm sheen instead of a white plastic hotspot.
        let skinLum = dot(base, vec3<f32>(0.2126, 0.7152, 0.0722));
        shine = mix(0.011, 0.019, smoothstep(0.03, 0.25, skinLum));
        rimTint = mix(vec3<f32>(1.0, 0.82, 0.70), vec3<f32>(1.0, 0.90, 0.84), smoothstep(0.04, 0.30, skinLum));
    } else if input.surface == ATHLETE_HAIR {
        base = hairOnSkin(texel, sitting.skin.rgb, sitting.hair.rgb);
        let hairLum = dot(base, vec3<f32>(0.2126, 0.7152, 0.0722));
        shine = mix(0.008, 0.018, smoothstep(0.01, 0.25, hairLum));
        rimTint = mix(base * 2.2 + vec3<f32>(0.04, 0.035, 0.03), vec3<f32>(0.95, 0.92, 0.88), smoothstep(0.02, 0.25, hairLum));
        // Light passes through thin locks, so one that faces away from the window is dim and not black.
        wrap = vec3<f32>(0.42);
        // Coverage by sample: a strand thinner than a pixel leaves part of it to what is behind.
        let covered = u32(clamp(texel.a * 4.0 + 0.5, 0.0, 4.0));
        samples = (1u << covered) - 1u;
    } else if input.surface == ATHLETE_EYES {
        base = eyeColour(texel, sitting.skin.rgb, sitting.hair.rgb);
        // Crisp studio window catchlight plus a softer secondary fill reflection where the lid leaves the cornea wet.
        let mirrored = reflect(-view, normalize(input.normal));
        let mainWin = smoothstep(0.925, 0.972, dot(mirrored, EYE_WINDOW)) * 2.4;
        let fillWin = smoothstep(0.890, 0.960, dot(mirrored, normalize(vec3<f32>(0.24, -0.10, 0.965)))) * 0.45;
        catching = (mainWin + fillWin) * smoothstep(0.05, 0.35, texel.a);
    } else {
        base = mix(sitting.shirt.rgb, sitting.trim.rgb, texel.g) * texel.r * 2.0;
        if input.surface == ATHLETE_TRIM {
            base = sitting.trim.rgb * texel.r * 2.0;
        }
        shine = 0.005;
    }

    // Under the jaw, close to the neck, hardly any of the room is seen.
    let under = smoothstep(0.02, -0.035, input.world.y - sitting.chin.y) * smoothstep(0.10, 0.02, sitting.chin.y - input.world.y - 0.06);
    let open = 1.0 - 0.58 * under * select(0.0, 1.0, input.surface == ATHLETE_SKIN);
    let room = mix(ROOM_BELOW, ROOM_ABOVE, normal.y * 0.5 + 0.5);
    let light = lambert(normal, KEY, wrap) * KEY_LIGHT * open + lambert(normal, FILL, wrap) * FILL_LIGHT * open
        + lambert(normal, RIM, wrap) * RIM_LIGHT * rimTint + room * open;
    let roughness = clamp(detail.a, 0.30, 1.0);
    let nv = max(dot(normal, view), 0.0);
    let edge = pow(1.0 - nv, 4.2) * smoothstep(0.04, 0.28, nv);
    let film = (glint(normal, view, KEY, roughness) * KEY_LIGHT + glint(normal, view, RIM, roughness) * RIM_LIGHT * rimTint) * shine
        + room * rimTint * edge * 0.07;
    let lit = base * light + film * open + catching * 0.72;
    var output: PortraitPixel;
    // A soft shoulder keeps the lit side of a pale face from burning out.
    output.colour = vec4<f32>(lit / (1.0 + 0.22 * lit), 1.0);
    output.mask = samples;
    return output;
}
