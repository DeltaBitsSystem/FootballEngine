// The FootballEngine match ball (Tools/AssetBench/briefs/ball.features.md): twelve thermally bonded panels with bowed
// seams, three tapered orbit strokes and a satin polyurethane skin. Everything is a function of the ball-space
// direction, so it turns with the ball and needs no texture. Relief is a height field in metres bent into the normal
// through screen-space surface gradients; each term fades once it is finer than a pixel, so a spinning ball never
// sparkles at broadcast distance.

const BALL_RADIUS: f32 = 0.11;
// A bonded seam: a narrow rounded groove about 2.5 mm wide and 0.95 mm deep, with soft beveled panel edges that catch
// subtle satin specular highlights opposite the shadowed groove wall.
const SEAM_HALF_WIDTH: f32 = 0.00105;
const SEAM_SHOULDER: f32 = 0.00135;
const SEAM_DEPTH: f32 = 0.00095;
const PANEL_CROWN: f32 = 0.00042;
// Printed panels stop just short of the seam, as the print is laid on each panel before bonding.
const PRINT_GAP: f32 = 0.0022;
// Two-scale embossed TPU micro-pebble grain: tactile 1.3 mm dimples plus fine 0.6 mm leather-grain texture.
const GRAIN_FREQUENCY: f32 = 720.0;
const GRAIN_DEPTH: f32 = 0.000078;
const MICRO_GRAIN_FREQUENCY: f32 = 1650.0;
const MICRO_GRAIN_DEPTH: f32 = 0.000032;
// The bow of every seam: a smooth warp of the direction before the panels are split.
const SEAM_BOW: f32 = 0.11;
const SEAM_BOW_FREQUENCY: f32 = 3.0;
// Adjacent dodecahedral panel centres are 63.4 degrees apart: the score margin per radian from the seam.
const MARGIN_PER_RADIAN: f32 = 1.051;
// Radians a stroke stops short of zero width: without it the dead part of each orbit stayed a half-inked hairline.
const STROKE_TIP: f32 = 0.004;
// The gold line along the coral stroke, in radians at the stroke's widest; it narrows with the stroke.
const GOLD_EDGE: f32 = 0.035;

const BALL_WHITE: vec3<f32> = vec3<f32>(0.75, 0.745, 0.725);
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
    // Rounded thermo-bonded seam profile: deep centre channel with smooth beveled panel shoulders.
    let groove = 1.0 - smoothstep(SEAM_HALF_WIDTH - SEAM_SHOULDER * 0.5, SEAM_HALF_WIDTH + SEAM_SHOULDER, seam);
    let grooveCore = 1.0 - smoothstep(SEAM_HALF_WIDTH * 0.25, SEAM_HALF_WIDTH * 1.15, seam);
    let grooveRelief = 1.0 - smoothstep(0.0018, 0.0045, footprint);
    let grainRelief = 1.0 - smoothstep(0.00045, 0.0014, footprint);
    let microRelief = 1.0 - smoothstep(0.00022, 0.00075, footprint);
    // Rounded hexagonal-style dimple cups + fine polyurethane pebble grain.
    let rawGrain = ballNoise(direction * BALL_RADIUS * GRAIN_FREQUENCY);
    let dimple = smoothstep(0.22, 0.78, rawGrain);
    let microGrain = ballNoise(direction * BALL_RADIUS * MICRO_GRAIN_FREQUENCY + vec3<f32>(11.3, 5.7, 19.1));

    // Subtle recessed rubber inflation valve ring centred cleanly inside one panel (only resolved in extreme close-up).
    let valveDir = normalize(vec3<f32>(0.42, 0.28, -0.86));
    let valveDist = acos(clamp(dot(direction, valveDir), -1.0, 1.0)) * BALL_RADIUS;
    let valveHole = 1.0 - smoothstep(0.0012, 0.0022, valveDist);
    let valveRing = (1.0 - smoothstep(0.0028, 0.0044, valveDist)) * (1.0 - valveHole);
    let valveRelief = -0.0008 * valveHole - 0.00025 * valveRing;

    let height = -SEAM_DEPTH * groove * grooveRelief
        + PANEL_CROWN * smoothstep(0.0015, 0.028, seam)
        + (GRAIN_DEPTH * dimple * grainRelief + MICRO_GRAIN_DEPTH * microGrain * microRelief) * (1.0 - 0.85 * groove)
        + valveRelief * grooveRelief;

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

    // Very subtle lived-in pitch patina breaks sterile CG uniformity while keeping the ball crisp and clean.
    let patina = ballNoise(direction * 7.5 + vec3<f32>(3.1, -2.4, 6.8));
    var base = BALL_WHITE * mix(0.965, 1.015, patina);
    base = mix(base, BALL_GOLD, gold);
    base = mix(base, BALL_CORAL, coralInk);
    base = mix(base, BALL_NAVY, navy);
    // Faint grass/scuff whisper on unprinted white areas, kept understated so it reads as match-played, not muddy.
    let scuff = smoothstep(0.66, 0.90, ballNoise(direction * 14.0 + vec3<f32>(9.2, 1.7, -4.3))) * (1.0 - max(max(navy, coralInk), gold));
    base = mix(base, base * vec3<f32>(0.93, 0.95, 0.89), scuff * 0.30);
    base = mix(base, vec3<f32>(0.05, 0.05, 0.055), max(valveHole * 0.92, valveRing * 0.35));

    let ink = max(max(navy, coralInk), gold);
    // Warm thermo-bonded seam shading: deep inside the groove channel while panel shoulders catch soft highlight.
    base = base * mix(1.0, 0.34, grooveCore) * mix(1.0, 0.80, groove);
    let grainRough = (0.5 - dimple) * 0.075 * grainRelief + (0.5 - microGrain) * 0.03 * microRelief;
    let baseRough = mix(0.36, 0.30, ink) + grainRough + scuff * 0.08;
    let wetBall = mix(1.0, 0.52, camera.weather.z);
    let roughness = clamp(mix(baseRough * wetBall, 0.64, grooveCore), 0.16, 0.75);

    // Surface gradient bump mapping from screen derivatives of the height.
    let r1 = cross(dPdy, normal);
    let r2 = cross(normal, dPdx);
    let det = dot(dPdx, r1);
    let surfaceGradient = sign(det) * (dpdx(height) * r1 + dpdy(height) * r2);
    let bent = normalize(abs(det) * normal - surfaceGradient);
    let ao = (1.0 - 0.48 * grooveCore - 0.14 * groove) * (1.0 - 0.45 * valveHole);
    var lit = shadeMaterial(base, bent, world, roughness, 0.0, ao, sunlightVisibility(world, normal), OPEN_AIR);
    // Subtle satin polyurethane clearcoat Fresnel sheen elevates close-up and floodlit broadcast specular response.
    let view = normalize(camera.position.xyz - world);
    let nv = max(dot(bent, view), 0.0);
    let coatFresnel = (0.03 + 0.97 * pow(1.0 - nv, 4.5)) * (1.0 - 0.75 * groove);
    let refl = reflect(-view, bent);
    let skyCoat = environmentLight(refl, 1) * camera.sunAndEnvironment.w;
    lit += coatFresnel * skyCoat * mix(0.18, 0.42, camera.weather.z) * ao;
    return lit;
}
