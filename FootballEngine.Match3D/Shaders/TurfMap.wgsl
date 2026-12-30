// What the turf keeps for a whole match: how it grew, how it was mown, where it is worn and which part of it the stands
// shade. Working that out took a dozen noises and up to twenty shadow reads for every pixel of every frame, so it is
// drawn once into two textures over the ground, and again when the light changes (TurfMap.fs).
@group(0) @binding(21) var turfLookMap: texture_2d<f32>;
@group(0) @binding(22) var turfWearMap: texture_2d<f32>;

struct Turf {
    // Tint of the grass's own pigment.
    tint: vec3<f32>,
    // Which way the mower left the blades, from -1 to 1 across a band.
    lean: f32,
    // How hard this place is played on, the tuft by tuft pattern in which it wears, and how evenly paint took here.
    wear: f32,
    scuff: f32,
    coat: f32,
    // Share of the sun the stands let through.
    sun: f32,
}

const TURF_MAP_HALF = vec2<f32>(TURF_MAP_HALF_LENGTH, TURF_MAP_HALF_WIDTH);
// The textures hold 0 to 1; these spread each value over that range.
const TINT_LOW: f32 = 0.85;
const TINT_RANGE: f32 = 0.30;
const LEAN_SCALE: f32 = 0.45;
const WEAR_SCALE: f32 = 1.0;

// Growth over the ground, without the clumps of the tile, which depend on the distance they are seen from.
fn turfTint(point: vec2<f32>) -> vec3<f32> {
    let growth = materialNoise(point * 0.37 + vec2<f32>(13.7, -8.1)) * 0.6 + materialNoise(point * 1.25 + vec2<f32>(-4.3, 23.6)) * 0.4;
    let tint = mix(vec3<f32>(0.95, 0.965, 0.94), vec3<f32>(1.045, 1.03, 1.01), smoothstep(0.2, 0.8, growth));
    // Real pitches vary in hue, not only brightness: lusher patches beside drier yellow-green ones over tens of
    // metres, which is what an aerial camera reads as a living surface.
    let hue = materialNoise(point * 0.045 + vec2<f32>(31.0, -12.0)) * 0.7 + materialNoise(point * 0.16 + vec2<f32>(-3.0, 8.0)) * 0.3;
    return tint * mix(vec3<f32>(1.05, 1.01, 0.94), vec3<f32>(0.95, 1.0, 1.02), smoothstep(0.3, 0.7, hue));
}

// Which way the mower left the blades at this point, from -1 to 1 across a band, zero along its edge.
fn mowingLean(point: vec2<f32>) -> f32 {
    let across = (point.x + PITCH_HALF_LENGTH) / PITCH_MOWING_BAND;
    let edge = round(across);
    // Each pass is steered by hand: its edge wanders a few centimetres over metres, and tufts straddle the cut.
    let wander = (materialNoise(vec2<f32>(point.y * 0.23, edge * 7.31)) - 0.5) * 0.14
        + (materialNoise(vec2<f32>(point.y * 1.9, edge * 3.77)) - 0.5) * 0.05
        + (materialNoise(point * 11.0) - 0.5) * 0.12;
    let placed = across + wander / PITCH_MOWING_BAND;
    let lean = smoothstep(-0.05, 0.05, sin(placed * 3.14159265359)) * 2.0 - 1.0;
    // Neither two passes nor all of one press the grass equally.
    let pressed = materialHash(vec2<i32>(i32(floor(placed)), 41));
    return lean * (0.90 + 0.10 * pressed) * (0.90 + 0.20 * materialNoise(point * 0.55 + vec2<f32>(3.1, 17.9)));
}

// Match wear: goalkeeper stance & diving arc across the 6-yard goalmouth, penalty spots, centre spot and touchline tracks.
fn turfWear(point: vec2<f32>) -> f32 {
    let keeperBox = vec2<f32>((abs(point.x) - (PITCH_HALF_LENGTH - 2.3)) / 3.6, point.y / 4.4);
    let goalWear = exp(-dot(keeperBox, keeperBox) * 1.25);
    let goalLineCrease = vec2<f32>((abs(point.x) - (PITCH_HALF_LENGTH - 0.85)) / 1.4, point.y / 3.2);
    let creaseWear = exp(-dot(goalLineCrease, goalLineCrease) * 1.6);
    let sixYardEdge = vec2<f32>((abs(point.x) - (PITCH_HALF_LENGTH - 5.4)) / 2.2, point.y / 6.2);
    let sixYardWear = exp(-dot(sixYardEdge, sixYardEdge) * 1.6);
    let penaltySpotPos = vec2<f32>(PITCH_HALF_LENGTH - PITCH_PENALTY_SPOT_DISTANCE, 0.0);
    let penDelta = vec2<f32>(abs(point.x), point.y) - penaltySpotPos;
    let penWear = exp(-dot(penDelta, penDelta) / 2.6);
    let centreWear = exp(-dot(point / vec2<f32>(6.5, 4.8), point / vec2<f32>(6.5, 4.8)));
    let assistantTrack = exp(-pow((abs(point.y) - (PITCH_HALF_WIDTH + 0.85)) / 0.72, 2.0))
        * smoothstep(0.0, 6.0, PITCH_HALF_LENGTH - abs(point.x));
    return max(
        max(max(goalWear * 0.64, creaseWear * 0.72), max(sixYardWear * 0.24, penWear * 0.42)),
        max(centreWear * 0.14, assistantTrack * 0.34)
    );
}

fn grownTurf(point: vec2<f32>) -> Turf {
    var turf: Turf;
    turf.tint = turfTint(point);
    turf.lean = mowingLean(point);
    turf.wear = turfWear(point);
    turf.scuff = materialNoise(point * 2.3) * 0.5 + materialNoise(point * 9.0 + vec2<f32>(6.3, 1.2)) * 0.5;
    turf.coat = materialNoise(point * 1.4 + vec2<f32>(8.8, 2.4));
    return turf;
}

fn turfAt(point: vec2<f32>) -> Turf {
    if any(abs(point) >= TURF_MAP_HALF) {
        // The parks of the town are turf too, far past the maps.
        var beyond = grownTurf(point);
        beyond.sun = 1.0;
        if camera.weather.x <= 0.5 {
            let world = vec3<f32>(point.x, 0.0, point.y);
            beyond.sun = stadiumVisibility(world, vec3<f32>(0.0, 1.0, 0.0), shadowRotation(world));
        }
        return beyond;
    }
    let uv = point / TURF_MAP_HALF * 0.5 + vec2<f32>(0.5);
    let look = textureSampleLevel(turfLookMap, environmentSampler, uv, 0.0);
    let used = textureSampleLevel(turfWearMap, environmentSampler, uv, 0.0);
    var turf: Turf;
    turf.tint = look.rgb * TINT_RANGE + vec3<f32>(TINT_LOW);
    turf.lean = (look.a - 0.5) / LEAN_SCALE;
    turf.wear = used.r / WEAR_SCALE;
    turf.scuff = used.g;
    turf.coat = used.b;
    turf.sun = used.a;
    return turf;
}

struct TurfMapVertex {
    @builtin(position) clip: vec4<f32>,
    @location(0) uv: vec2<f32>,
}

@vertex fn turfMapVs(@builtin(vertex_index) vertex: u32) -> TurfMapVertex {
    let corner = vec2<f32>(f32((vertex << 1u) & 2u), f32(vertex & 2u));
    var output: TurfMapVertex;
    output.clip = vec4<f32>(corner * 2.0 - vec2<f32>(1.0), 0.0, 1.0);
    output.uv = vec2<f32>(corner.x, 1.0 - corner.y);
    return output;
}

struct TurfMaps {
    @location(0) look: vec4<f32>,
    @location(1) wear: vec4<f32>,
}

@fragment fn turfMapFs(input: TurfMapVertex) -> TurfMaps {
    let point = (input.uv * 2.0 - vec2<f32>(1.0)) * TURF_MAP_HALF;
    let turf = grownTurf(point);
    let world = vec3<f32>(point.x, 0.0, point.y);
    // Turning the disk four times costs nothing here and leaves no grain in the edge of a roof's shadow.
    var sun = 0.0;
    for (var turn = 0; turn < 4; turn += 1) {
        let angle = f32(turn) * 0.39269908;
        sun += stadiumVisibility(world, vec3<f32>(0.0, 1.0, 0.0), mat2x2<f32>(cos(angle), sin(angle), -sin(angle), cos(angle)));
    }
    var maps: TurfMaps;
    maps.look = vec4<f32>((turf.tint - vec3<f32>(TINT_LOW)) / TINT_RANGE, turf.lean * LEAN_SCALE + 0.5);
    maps.wear = vec4<f32>(turf.wear * WEAR_SCALE, turf.scuff, turf.coat, sun * 0.25);
    return maps;
}
