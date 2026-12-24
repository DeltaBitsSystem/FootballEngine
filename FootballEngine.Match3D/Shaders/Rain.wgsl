// Falling rain as streaks around the lens. Every drop's place comes from its number, so nothing is stored or uploaded.
// RAIN_DROPS mirrors ProceduralScenePassSettings.rain.
const RAIN_DROPS: f32 = 40000.0;
// The box the drops repeat in, in metres, a little in front of the lens.
const RAIN_BOX: vec3<f32> = vec3<f32>(26.0, 16.0, 26.0);
const RAIN_SPEED: f32 = 8.5;
const RAIN_SLANT: vec2<f32> = vec2<f32>(0.10, 0.05);
// What a drop crosses while a television shutter is open.
const RAIN_STREAK: f32 = 0.13;
const RAIN_WIDTH: f32 = 0.0013;

struct RainVertexOutput {
    @builtin(position) clip: vec4<f32>,
    @location(0) across: f32,
    @location(1) strength: f32,
    @location(2) world: vec3<f32>,
}

fn rainHash(seed: f32) -> vec3<f32> {
    return fract(sin(vec3<f32>(seed, seed + 71.7, seed + 193.1) * vec3<f32>(12.9898, 78.233, 37.719)) * 43758.5453);
}

@vertex fn rainVs(@builtin(vertex_index) vertex: u32, @builtin(instance_index) drop: u32) -> RainVertexOutput {
    var output: RainVertexOutput;
    let place = rainHash(f32(drop) * 0.731);
    let fall = normalize(vec3<f32>(RAIN_SLANT.x, -1.0, RAIN_SLANT.y));
    let far = camera.inverseViewProjection * vec4<f32>(0.0, 0.0, 0.5, 1.0);
    let ahead = normalize(far.xyz / far.w - camera.position.xyz);
    let centre = camera.position.xyz + ahead * RAIN_BOX.x * 0.5;
    let travelled = place * RAIN_BOX + fall * RAIN_SPEED * (0.85 + 0.3 * place.x) * camera.position.w;
    // Wrapped around the lens, so the box follows it without any drop being carried along.
    let world = centre + (fract((travelled - centre) / RAIN_BOX) - vec3<f32>(0.5)) * RAIN_BOX;
    let corner = vec2<f32>(f32((vertex == 1u) || (vertex == 2u) || (vertex == 4u)), f32((vertex == 2u) || (vertex == 4u) || (vertex == 5u)));
    let toEye = camera.position.xyz - world;
    let distance = length(toEye);
    let side = normalize(cross(fall, toEye));
    // A streak thinner than a pixel is drawn a pixel wide and that much fainter.
    let pixel = distance * 0.00045;
    let width = max(RAIN_WIDTH, pixel);
    let point = world + side * (corner.x - 0.5) * width + fall * (corner.y - 0.5) * RAIN_STREAK;
    output.clip = camera.viewProjection * vec4<f32>(point, 1.0);
    output.across = corner.y;
    output.world = world;
    let raining = f32(f32(drop) < RAIN_DROPS * camera.weather.w);
    output.strength = raining * RAIN_WIDTH / width * smoothstep(2.0, 4.5, distance) * (1.0 - smoothstep(9.0, 13.0, distance)) * f32(world.y > 0.0);
    return output;
}

@fragment fn rainFs(input: RainVertexOutput) -> @location(0) vec4<f32> {
    let ends = smoothstep(0.0, 0.35, input.across) * (1.0 - smoothstep(0.65, 1.0, input.across));
    let cloud = CLOUD_TINT * 0.35 * camera.sunAndEnvironment.w;
    let lamps = camera.sunRadiance.rgb * 0.75;
    let light = mix(cloud, lamps, camera.weather.x);
    let cover = input.strength * ends * 0.5;
    return vec4<f32>(light * cover, cover);
}
