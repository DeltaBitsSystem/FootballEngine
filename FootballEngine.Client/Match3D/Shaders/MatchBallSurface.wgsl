// The FootballEngine match ball (Tools/AssetBench/briefs/ball.features.md): twelve thermally bonded panels with bowed
// seams, three tapered orbit strokes and a satin polyurethane skin. Everything is a function of the ball-space
// direction, so it turns with the ball and needs no texture. Relief is a height field in metres bent into the normal
// through screen-space surface gradients; each term fades once it is finer than a pixel, so a spinning ball never
// sparkles at broadcast distance.

const BALL_RADIUS: f32 = 0.11;
// A bonded seam: a narrow rounded groove about 2.5 mm wide and 0.9 mm deep, between panels domed by 0.35 mm. A wider,
// shallower groove read as a raised pale rod under the sun.
const SEAM_HALF_WIDTH: f32 = 0.0011;
const SEAM_SHOULDER: f32 = 0.0009;
const SEAM_DEPTH: f32 = 0.0009;
const PANEL_CROWN: f32 = 0.00035;
// Printed panels stop just short of the seam, as the print is laid on each panel before bonding.
const PRINT_GAP: f32 = 0.0022;
// Embossed grain: dimples about a millimetre across and 40 microns deep.
const GRAIN_FREQUENCY: f32 = 900.0;
const GRAIN_DEPTH: f32 = 0.00004;
// The bow of every seam: a smooth warp of the direction before the panels are split.
const SEAM_BOW: f32 = 0.11;
const SEAM_BOW_FREQUENCY: f32 = 3.0;
// Adjacent dodecahedral panel centres are 63.4 degrees apart: the score margin per radian from the seam.
const MARGIN_PER_RADIAN: f32 = 1.051;
// Radians a stroke stops short of zero width: without it the dead part of each orbit stayed a half-inked hairline.
const STROKE_TIP: f32 = 0.004;
// The gold line along the coral stroke, in radians at the stroke's widest; it narrows with the stroke.
const GOLD_EDGE: f32 = 0.035;

const BALL_WHITE: vec3<f32> = vec3<f32>(0.74, 0.74, 0.72);
const BALL_NAVY: vec3<f32> = vec3<f32>(0.02, 0.04, 0.11);
const BALL_CORAL: vec3<f32> = vec3<f32>(0.70, 0.13, 0.07);
const BALL_GOLD: vec3<f32> = vec3<f32>(0.80, 0.55, 0.10);

fn ballHash(cell: vec3<i32>) -> f32 {
    var h = u32(cell.x) * 73856093u ^ u32(cell.y) * 19349663u ^ u32(cell.z) * 83492791u;
    h = (h ^ (h >> 15u)) * 2246822519u;
    h = (h ^ (h >> 13u)) * 3266489917u;
    return f32((h ^ (h >> 16u)) & 0x00ffffffu) / 16777215.0;
}

fn ballNoise(p: vec3<f32>) -> f32 {
    let cell = vec3<i32>(floor(p));
    let f = fract(p);
    let u = f * f * (3.0 - 2.0 * f);
    let x00 = mix(ballHash(cell), ballHash(cell + vec3<i32>(1, 0, 0)), u.x);
    let x10 = mix(ballHash(cell + vec3<i32>(0, 1, 0)), ballHash(cell + vec3<i32>(1, 1, 0)), u.x);
    let x01 = mix(ballHash(cell + vec3<i32>(0, 0, 1)), ballHash(cell + vec3<i32>(1, 0, 1)), u.x);
    let x11 = mix(ballHash(cell + vec3<i32>(0, 1, 1)), ballHash(cell + vec3<i32>(1, 1, 1)), u.x);
    return mix(mix(x00, x10, u.y), mix(x01, x11, u.y), u.z);
}

// Distance in metres from this point to the nearest seam, from the two best dodecahedral panel scores.
fn seamDistance(direction: vec3<f32>) -> f32 {
    let bow = vec3<f32>(
        sin(direction.y * SEAM_BOW_FREQUENCY + 0.7),
        sin(direction.z * SEAM_BOW_FREQUENCY + 2.1),
        sin(direction.x * SEAM_BOW_FREQUENCY + 4.3));
    let warped = normalize(direction + bow * SEAM_BOW);
    let golden = 1.61803398875;
    var best = -2.0;
    var second = -2.0;
    for (var face = 0u; face < 12u; face += 1u) {
        let axis = face / 4u;
        let a = select(-1.0, 1.0, (face & 1u) != 0u);
        let b = select(-golden, golden, (face & 2u) != 0u);
        var centre = vec3<f32>(b, 0.0, a);
        if axis == 0u { centre = vec3<f32>(0.0, a, b); }
        else if axis == 1u { centre = vec3<f32>(a, b, 0.0); }
        let score = dot(warped, normalize(centre));
        if score > best {
            second = best;
            best = score;
        } else {
            second = max(second, score);
        }
    }
    return (best - second) / MARGIN_PER_RADIAN * BALL_RADIUS;
}

// One orbit stroke: a band about a tilted axis that swells and tapers over part of its turn. Returns the signed
// distance in radians outside the band (negative inside) and the stroke's taper there, 0 outside its arc.
fn orbitStroke(direction: vec3<f32>, axis: vec3<f32>, latitude: f32, halfWidth: f32, start: f32, span: f32) -> vec2<f32> {
    let along = normalize(cross(axis, vec3<f32>(0.31, 0.89, 0.33)));
    let across = cross(axis, along);
    let turn = atan2(dot(direction, across), dot(direction, along));
    let t = fract((turn - start) / 6.28318530718) * 6.28318530718 / span;
    // A swell in the middle and pointed ends, so each stroke reads as a swoosh and never as a band of a flag.
    let taper = select(0.0, pow(sin(3.14159265359 * clamp(t, 0.0, 1.0)), 1.2), t < 1.0);
    return vec2<f32>(abs(asin(clamp(dot(direction, axis), -1.0, 1.0)) - latitude) - halfWidth * taper + STROKE_TIP, taper);
}

// The edge softens over one pixel's angle on the ball. fwidth of the stroke distance itself spikes where atan2 wraps
// and drew a thin false line across the panels.
fn strokeInk(distance: f32, pixelAngle: f32) -> f32 {
    return 1.0 - smoothstep(-pixelAngle, pixelAngle, distance);
}

fn shadeMatchBall(uv: vec2<f32>, normal: vec3<f32>, world: vec3<f32>) -> vec3<f32> {
    let phi = uv.x * 6.28318530718;
    let theta = uv.y * 3.14159265359;
    let direction = vec3<f32>(sin(theta) * cos(phi), cos(theta), sin(theta) * sin(phi));
    let dPdx = dpdx(world);
    let dPdy = dpdy(world);
    // Metres covered by one pixel: decides which relief can still be resolved.
    let footprint = max(length(dPdx), length(dPdy));

    let seam = seamDistance(direction);
    let groove = 1.0 - smoothstep(SEAM_HALF_WIDTH - SEAM_SHOULDER, SEAM_HALF_WIDTH + SEAM_SHOULDER, seam);
    let grooveRelief = 1.0 - smoothstep(0.0015, 0.004, footprint);
    let grainRelief = 1.0 - smoothstep(0.0003, 0.0009, footprint);
    let grain = ballNoise(direction * BALL_RADIUS * GRAIN_FREQUENCY);
    let height = -SEAM_DEPTH * groove * grooveRelief
        + PANEL_CROWN * smoothstep(0.002, 0.03, seam)
        + GRAIN_DEPTH * grain * grainRelief;

    // Three strokes on circles tilted so that every view of the ball shows at least one, and a spin moves them.
    let navyA = orbitStroke(direction, normalize(vec3<f32>(0.35, 0.86, -0.37)), 0.18, 0.22, 0.4, 2.9);
    let coral = orbitStroke(direction, normalize(vec3<f32>(-0.78, 0.12, 0.61)), -0.24, 0.12, 2.2, 2.4);
    let navyB = orbitStroke(direction, normalize(vec3<f32>(0.42, -0.55, -0.72)), 0.30, 0.16, 4.6, 2.2);
    let printed = smoothstep(PRINT_GAP, PRINT_GAP + max(footprint, 0.0004), seam);
    let pixelAngle = max(footprint / BALL_RADIUS, 0.0005);
    let navy = max(strokeInk(navyA.x, pixelAngle), strokeInk(navyB.x, pixelAngle)) * printed;
    let coralInk = strokeInk(coral.x, pixelAngle) * printed;
    // A thin gold line rides the coral stroke's edge.
    let gold = clamp(strokeInk(coral.x - GOLD_EDGE * coral.y, pixelAngle) - strokeInk(coral.x, pixelAngle), 0.0, 1.0) * printed;

    var base = BALL_WHITE;
    base = mix(base, BALL_GOLD, gold);
    base = mix(base, BALL_CORAL, coralInk);
    base = mix(base, BALL_NAVY, navy);
    let ink = max(max(navy, coralInk), gold);
    // The groove's own shade: it still reads as a line where its relief has faded.
    base = base * (1.0 - 0.8 * groove);
    let roughness = mix(mix(0.38, 0.32, ink), 0.62, groove);

    // Surface gradient bump mapping from screen derivatives of the height.
    let r1 = cross(dPdy, normal);
    let r2 = cross(normal, dPdx);
    let det = dot(dPdx, r1);
    let surfaceGradient = sign(det) * (dpdx(height) * r1 + dpdy(height) * r2);
    let bent = normalize(abs(det) * normal - surfaceGradient);
    let ao = 1.0 - 0.5 * groove;
    return shadeMaterial(base, bent, world, roughness, 0.0, ao, sunlightVisibility(world, normal), OPEN_AIR);
}
