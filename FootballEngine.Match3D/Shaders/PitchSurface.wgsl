struct GrassSample {
    colour: vec3<f32>,
    normal: vec3<f32>,
    // Ambient occlusion, roughness, and canopy height as a share of CANOPY_DEPTH's full depth.
    properties: vec3<f32>,
}

// The three randomly shifted copies of the tile that meet at this point, and how much each shows.
struct GrassTiles {
    offsets: array<vec2<f32>, 3>,
    weights: vec3<f32>,
    dominant: u32,
}

// How sharply one copy takes over from the next. Plain averages of three swards wash out every blade.
const TILE_SHARPNESS: f32 = 4.0;
// Depth the relief march gives the sward. Match turf is cut near 25 mm; soles press the top few of them.
const CANOPY_DEPTH: f32 = 0.026;
const RELIEF_STEPS: i32 = 10;
const CANOPY_SHADOW_STEPS: i32 = 5;
// Relief pays for itself while a pixel is smaller than a tuft; extend slightly into mid-ground so turf stays fibrous.
const RELIEF_FADE: vec2<f32> = vec2<f32>(0.018, 0.052);
// Mean sunlight the canopy lets through to itself, used where single blades are no longer resolved.
const CANOPY_SUN: f32 = 0.84;

fn grassTiles(uv: vec2<f32>) -> GrassTiles {
    // Continuous triangular blending hides repeated tufts without UV seams or changing mip footprints.
    let skew = vec2<f32>(uv.x - uv.y * 0.577350269, uv.y * 1.154700538) * 0.22;
    let cell = vec2<i32>(floor(skew));
    let f = fract(skew);
    var vertices = array<vec2<i32>, 3>(cell, cell + vec2<i32>(1, 0), cell + vec2<i32>(0, 1));
    var weights = vec3<f32>(1.0 - f.x - f.y, f.x, f.y);
    if f.x + f.y > 1.0 {
        vertices = array<vec2<i32>, 3>(cell + vec2<i32>(1, 1), cell + vec2<i32>(0, 1), cell + vec2<i32>(1, 0));
        weights = vec3<f32>(f.x + f.y - 1.0, 1.0 - f.x, 1.0 - f.y);
    }
    var tiles: GrassTiles;
    weights = pow(weights, vec3<f32>(TILE_SHARPNESS));
    tiles.weights = weights / (weights.x + weights.y + weights.z);
    for (var i = 0u; i < 3u; i += 1u) {
        tiles.offsets[i] = vec2<f32>(materialHash(vertices[i]), materialHash(vertices[i] + vec2<i32>(17, 53))) * 31.0;
        if tiles.weights[i] > tiles.weights[tiles.dominant] {
            tiles.dominant = i;
        }
    }
    return tiles;
}

fn grassSample(tilesIn: GrassTiles, uv: vec2<f32>, dx: vec2<f32>, dy: vec2<f32>) -> GrassSample {
    var tiles = tilesIn;
    var result: GrassSample;
    for (var i = 0u; i < 3u; i += 1u) {
        // Sharpened weights leave most points with one visible copy; the others are not worth three fetches each.
        if tiles.weights[i] < 0.02 {
            continue;
        }
        let coordinate = uv + tiles.offsets[i];
        result.colour += textureSampleGrad(turfColour, surfaceSampler, coordinate, dx, dy).rgb * tiles.weights[i];
        let relief = textureSampleGrad(turfRelief, surfaceSampler, coordinate, dx, dy);
        let surface = textureSampleGrad(turfSurface, surfaceSampler, coordinate, dx, dy);
        result.normal += (relief.rgb * 2.0 - 1.0) * tiles.weights[i];
        result.properties += vec3<f32>(surface.r, relief.a, surface.b) * tiles.weights[i];
    }
    result.normal = normalize(result.normal);
    return result;
}

fn canopyHeight(uv: vec2<f32>, level: f32) -> f32 {
    return textureSampleLevel(turfSurface, surfaceSampler, uv, level).b;
}

struct CanopyHit {
    // Shift from the point on the turf plane to the blade the eye really meets, in tile coordinates.
    shift: vec2<f32>,
    sun: f32,
}

// Follows the view ray down through the sward until it meets a blade, then looks back up towards the sun. Every pixel
// near the lens finds its own blade, its own gap and its own small shadow, at a density no blade geometry could draw.
fn canopyRelief(uv: vec2<f32>, view: vec3<f32>, footprint: f32) -> CanopyHit {
    let level = max(log2(footprint / PITCH_GRASS_TILE * f32(textureDimensions(turfSurface).x)) - 0.5, 0.0);
    // Near the horizon the ray would cross many tufts per step and tear, so its slope is bounded.
    let slope = view.xz * vec2<f32>(-1.0, 1.0) / max(view.y, 0.30) * CANOPY_DEPTH / PITCH_GRASS_TILE;
    var depth = 0.0;
    var above = 1.0 - canopyHeight(uv, level);
    var before = above;
    let stride = 1.0 / f32(RELIEF_STEPS);
    for (var i = 0; i < RELIEF_STEPS && above > depth; i += 1) {
        before = above - depth;
        depth += stride;
        above = 1.0 - canopyHeight(uv + slope * depth, level);
    }
    // One secant step lands between the last two layers, so the steps do not show as terraces.
    let past = depth - above;
    depth -= stride * clamp(past / max(past + before, 0.0001), 0.0, 1.0);
    var hit: CanopyHit;
    hit.shift = slope * depth;
    let light = camera.sunAndEnvironment.xyz;
    let climb = light.xz * vec2<f32>(1.0, -1.0) / max(light.y, 0.25) * CANOPY_DEPTH / PITCH_GRASS_TILE;
    var blocked = 0.0;
    for (var i = 1; i <= CANOPY_SHADOW_STEPS; i += 1) {
        let rise = 0.5 * f32(i) / f32(CANOPY_SHADOW_STEPS);
        blocked = max(blocked, canopyHeight(uv + hit.shift + climb * rise, level) - (1.0 - depth) - rise);
    }
    // Thin blades pass part of the light, so even a covered one keeps some sun.
    hit.sun = 1.0 - 0.85 * smoothstep(0.0, 0.26, blocked);
    return hit;
}

// Clumps: the tile read again at a larger size, always from a mip coarse enough to have lost its blades. Enlarged
// blades are the tell of a stretched floor texture; only the soft unevenness between tufts may be reused.
const CLUMP_TILE: f32 = 5.3;
const CLUMP_LEVEL: f32 = 4.0;
const CLUMP_CONTRAST: f32 = 0.55;

// Soft unevenness between tufts, as a tint on the tile's pigment. Shared by the turf and the blades that stand on it.
fn turfClumps(point: vec2<f32>, footprint: f32) -> vec3<f32> {
    let mean = textureSampleLevel(turfColour, surfaceSampler, vec2<f32>(0.5), 10.0).rgb;
    // Turned so no repeat lines up with the pitch's own straight lines.
    let turned = mat2x2<f32>(0.825, 0.565, -0.565, 0.825) * point / CLUMP_TILE;
    let level = max(log2(footprint / CLUMP_TILE * f32(textureDimensions(turfColour).x)), CLUMP_LEVEL);
    let clump = textureSampleLevel(turfColour, surfaceSampler, turned, level).rgb / mean;
    return mix(vec3<f32>(1.0), clump, CLUMP_CONTRAST);
}

fn pitchSegmentDistance(point: vec2<f32>, a: vec2<f32>, b: vec2<f32>) -> f32 {
    let axis = b - a;
    let t = clamp(dot(point - a, axis) / dot(axis, axis), 0.0, 1.0);
    return distance(point, a + axis * t);
}

fn pitchBoxDistance(point: vec2<f32>, halfSize: vec2<f32>) -> f32 {
    let q = abs(point) - halfSize;
    return length(max(q, vec2<f32>(0.0))) + min(max(q.x, q.y), 0.0);
}

fn pitchPaintDistance(pointInput: vec2<f32>) -> f32 {
    let point = abs(pointInput);
    let boundary = vec2<f32>(PITCH_HALF_LENGTH, PITCH_HALF_WIDTH) - PITCH_HALF_STROKE;
    var distanceToPaint = abs(pitchBoxDistance(point, boundary)) - PITCH_HALF_STROKE;
    distanceToPaint = min(distanceToPaint, pitchSegmentDistance(point, vec2<f32>(0.0, -boundary.y), vec2<f32>(0.0, boundary.y)) - PITCH_HALF_STROKE);
    distanceToPaint = min(distanceToPaint, abs(length(point) - PITCH_CENTER_RADIUS) - PITCH_HALF_STROKE);
    distanceToPaint = min(distanceToPaint, length(point) - PITCH_SPOT_RADIUS);
    // The half with the point in it is always the nearer one, so its mirror needs no look.
    for (var area = 0u; area < 2u; area += 1u) {
        let depth = select(PITCH_PENALTY_DEPTH, PITCH_GOAL_DEPTH, area == 1u);
        let span = select(PITCH_PENALTY_HALF_WIDTH, PITCH_GOAL_HALF_WIDTH, area == 1u);
        let front = PITCH_HALF_LENGTH - depth;
        distanceToPaint = min(distanceToPaint, pitchSegmentDistance(point, vec2<f32>(front, -span), vec2<f32>(front, span)) - PITCH_HALF_STROKE);
        distanceToPaint = min(distanceToPaint, pitchSegmentDistance(point, vec2<f32>(front, span), vec2<f32>(boundary.x, span)) - PITCH_HALF_STROKE);
    }
    let spot = vec2<f32>(PITCH_HALF_LENGTH - PITCH_PENALTY_SPOT_DISTANCE, 0.0);
    distanceToPaint = min(distanceToPaint, distance(point, spot) - PITCH_SPOT_RADIUS);
    let arc = max(abs(distance(point, spot) - PITCH_CENTER_RADIUS) - PITCH_HALF_STROKE, point.x - (PITCH_HALF_LENGTH - PITCH_PENALTY_DEPTH));
    distanceToPaint = min(distanceToPaint, arc);
    let nearestCorner = select(vec2<f32>(-PITCH_HALF_LENGTH, -PITCH_HALF_WIDTH), vec2<f32>(PITCH_HALF_LENGTH, PITCH_HALF_WIDTH), point >= vec2<f32>(0.0));
    distanceToPaint = min(distanceToPaint, abs(distance(point, nearestCorner) - PITCH_CORNER_RADIUS) - PITCH_HALF_STROKE);
    return max(distanceToPaint, pitchBoxDistance(point, vec2<f32>(PITCH_HALF_LENGTH, PITCH_HALF_WIDTH)));
}

// A finite step rather than fwidth: the distance folds on each stroke's centre, which a two-pixel difference
// straddles on thin lines. The sign of the direction is irrelevant to the width measured along it.
const PAINT_GRADIENT_STEP: f32 = 0.002;

// Half width of the pixel across the stroke. Along a receding line the footprint is metres long and must not blur it.
fn paintFilterWidth(point: vec2<f32>, paintDistance: f32, dx: vec2<f32>, dy: vec2<f32>, footprint: f32) -> f32 {
    var width = footprint;
    if abs(paintDistance) < footprint + 2.0 * PITCH_HALF_STROKE {
        let gradient = vec2<f32>(pitchPaintDistance(point + vec2<f32>(PAINT_GRADIENT_STEP, 0.0)),
                                 pitchPaintDistance(point + vec2<f32>(0.0, PAINT_GRADIENT_STEP))) - vec2<f32>(paintDistance);
        let magnitude = length(gradient);
        if magnitude > 0.1 * PAINT_GRADIENT_STEP {
            let across = gradient / magnitude;
            width = length(vec2<f32>(dot(dx, across), dot(dy, across)));
        }
    }
    // A pixel to each side: with less, a white edge over dark grass still showed its steps once tone mapped.
    return max(width, 0.0005);
}

// Water-based line paint, slightly warm and never the pure white of a screen colour.
const PAINT_PIGMENT: vec3<f32> = vec3<f32>(0.71, 0.715, 0.67);
const PAINT_GAP_COVER: f32 = 0.45;

// Half the width of a boot, and the leg above it: together they hide the part of the sky that a standing man hides from
// the grass at his feet. In the shade there is no other shadow to hold him to the ground.
const SOLE_RADIUS = 0.05;
const LEG_RADIUS = 0.07;
const LEG_HEIGHT = 0.85;
// Beyond this a pair of legs hides less than a hundredth of the sky.
const CONTACT_REACH = 1.6;
const ACTORS = 25u;
const BALL_ROOT = 22u;

// Share of the sky a small sphere hides from flat ground, seen from the point under `offset`.
fn sphereCover(offset: vec3<f32>, radius: f32) -> f32 {
    let squared = max(dot(offset, offset), radius * radius);
    return clamp(offset.y / sqrt(squared), 0.0, 1.0) * radius * radius / squared;
}

// Tight ground-contact shadow right beneath grounded boots and the ball, closing the shadow-map bias gap so studs
// and soles visually seat into the grass even under bright direct sunlight.
fn soleContact(world: vec3<f32>) -> f32 {
    var lit = 1.0;
    for (var actor = 0u; actor < ACTORS; actor += 1u) {
        let first = camera.contacts[actor * 4u].xyz;
        let away = first.xz - world.xz;
        if first.y < -1.0 || dot(away, away) > 0.64 {
            continue;
        }
        for (var side = 0u; side < 2u; side += 1u) {
            let heel = camera.contacts[actor * 4u + side * 2u].xyz;
            let toe = camera.contacts[actor * 4u + side * 2u + 1u].xyz;
            let along = toe - heel;
            let nearest = heel + along * clamp(dot(world - heel, along) / max(dot(along, along), 1e-6), 0.0, 1.0);
            let h = max(nearest.y - world.y, 0.0);
            if h < 0.07 {
                let d = distance(nearest.xz, world.xz);
                let ground = 1.0 - smoothstep(0.005, 0.065, h);
                let under = 1.0 - smoothstep(0.032, 0.095, d);
                lit *= 1.0 - 0.68 * ground * under;
            }
        }
    }
    let ball = camera.rootTransforms[BALL_ROOT][3].xyz;
    let ballH = max(ball.y - BALL_RADIUS - world.y, 0.0);
    if ballH < 0.08 {
        let d = distance(ball.xz, world.xz);
        let under = 1.0 - smoothstep(BALL_RADIUS * 0.45, BALL_RADIUS * 1.15, d);
        lit *= 1.0 - 0.62 * (1.0 - smoothstep(0.0, 0.08, ballH)) * under;
    }
    return lit;
}

// How much of the sky the boots, legs and ball leave open to the grass at `world`.
fn openToSky(world: vec3<f32>) -> f32 {
    var open = 1.0;
    for (var actor = 0u; actor < ACTORS; actor += 1u) {
        let first = camera.contacts[actor * 4u].xyz;
        let away = first.xz - world.xz;
        if first.y < -1.0 || dot(away, away) > CONTACT_REACH * CONTACT_REACH {
            continue;
        }
        for (var side = 0u; side < 2u; side += 1u) {
            let heel = camera.contacts[actor * 4u + side * 2u].xyz;
            let toe = camera.contacts[actor * 4u + side * 2u + 1u].xyz;
            let along = toe - heel;
            let nearest = heel + along * clamp(dot(world - heel, along) / max(dot(along, along), 1e-6), 0.0, 1.0);
            open *= 1.0 - sphereCover(nearest + vec3<f32>(0.0, SOLE_RADIUS, 0.0) - world, SOLE_RADIUS);
            // An upright cylinder from the ankle to the hip, weighted by how squarely each part of the sky lights the
            // ground; a raised foot lifts its lower end.
            let reach = max(distance(heel.xz, world.xz), LEG_RADIUS);
            let low = max(heel.y - world.y, 0.0);
            let high = low + LEG_HEIGHT;
            let squared = reach * reach;
            let share = high * high / (high * high + squared) - low * low / (low * low + squared);
            open *= 1.0 - LEG_RADIUS / (3.14159265359 * reach) * share;
        }
    }
    let ball = camera.rootTransforms[BALL_ROOT][3].xyz;
    return open * (1.0 - sphereCover(ball - world, BALL_RADIUS));
}

// A standing man as the lamps see him: an upright capsule over the middle of his boots.
const MAN_HEIGHT = 1.72;
const MAN_RADIUS = 0.17;
// Past this the lowest lamp's ray clears a man's head.
const LAMP_SHADOW_REACH = 2.7;

// How much of each far lamp the men leave open to the grass. Only the nearest lamp's shadows are traced from the real
// bodies; each of these takes a quarter of the light away, where an upright shape is all the eye can make out.
fn lampsOpen(world: vec3<f32>) -> vec3<f32> {
    var lamps = FAR_LAMPS;
    var open = vec3<f32>(1.0);
    for (var actor = 0u; actor < ACTORS; actor += 1u) {
        let heel = camera.contacts[actor * 4u].xyz;
        let near = heel.xz - world.xz;
        // Almost all the grass is far from everybody, and leaves here before any lamp is looked at.
        if dot(near, near) > LAMP_SHADOW_REACH * LAMP_SHADOW_REACH || heel.y < -1.0 {
            continue;
        }
        let away = 0.5 * (near + camera.contacts[actor * 4u + 2u].xz - world.xz);
        for (var index = 0; index < 3; index += 1) {
            let level = lamps[index].xz;
            let reach = length(level);
            let flat = level / reach;
            let along = dot(away, flat);
            if along < -MAN_RADIUS {
                continue;
            }
            let aside = abs(away.x * flat.y - away.y * flat.x);
            // The ray towards the lamp passes the man at this height, and the lamp's width softens what lies further out.
            let height = along * lamps[index].y / reach;
            let soft = 0.05 + 0.05 * max(along, 0.0);
            let width = mix(0.7, 1.15, smoothstep(0.7, 1.1, height)) * mix(1.0, 0.6, smoothstep(1.35, 1.5, height)) * MAN_RADIUS;
            let cover = (1.0 - smoothstep(width - soft, width + soft, aside)) * (1.0 - smoothstep(MAN_HEIGHT - 2.0 * soft, MAN_HEIGHT + soft, height));
            open[index] *= 1.0 - cover;
        }
    }
    return open;
}

// Which way the lighter pass along the pitch leaves its blades leaning, -1 to 1.
fn mowingCross(z: f32) -> f32 {
    let band = (z + PITCH_HALF_WIDTH) / (PITCH_MOWING_BAND * 1.15);
    return smoothstep(-0.12, 0.12, sin(band * 3.14159265359)) * 2.0 - 1.0;
}

// Mowing stripes are not paint: the mower travels across the pitch (along z) and leaves the blades of each band
// leaning one way. A band looks light when its blades lean away from the viewer (we see their lit, waxy upper
// sides) and dark when they lean towards us (shadowed tips). A second, lighter pass along the pitch crosses the
// first, which gives the checkerboard of a well kept ground. Returns how much lighter the grass looks.
fn mowingStripe(view: vec3<f32>, lean: f32, crossLean: f32) -> f32 {
    let viewFlat = normalize(vec2<f32>(view.x, view.z) + vec2<f32>(1e-4, 0.0));
    // Grazing views see more blade side, so the stripe contrast grows as the camera lowers.
    let grazing = 1.0 - clamp(view.y, 0.0, 1.0);
    // From overhead the view no longer separates the bands; the sun does: bands leaning towards it reflect more.
    let sunSide = select(-1.0, 1.0, camera.sunAndEnvironment.z >= 0.0);
    return -lean * viewFlat.y * (0.050 + 0.075 * grazing)
        + lean * sunSide * 0.070 * (1.0 - grazing)
        - crossLean * viewFlat.x * (0.040 + 0.065 * grazing)
        + crossLean * 0.040 * (1.0 - grazing);
}

// Wet blades are darker and richer in colour, with a physical satin-wet water film (0.36..0.48 roughness) that catches
// broad floodlight and sky sheen across damp patches without flat-mirror speckle along mowing stripes.
const WET_TURF_DARK: f32 = 0.68;
const WET_TURF_ROUGHNESS: f32 = 0.40;

fn shadePitch(world: vec3<f32>, surface: u32, dx: vec3<f32>, dy: vec3<f32>) -> vec3<f32> {
    let toTile = vec2<f32>(1.0, -1.0) / PITCH_GRASS_TILE;
    let uv = world.xz * toTile;
    let footprint = max(length(dx.xz), length(dy.xz));
    let view = normalize(camera.position.xyz - world);
    var tiles = grassTiles(uv);
    let reliefFade = 1.0 - smoothstep(RELIEF_FADE.x, RELIEF_FADE.y, footprint);
    var hit = CanopyHit(vec2<f32>(0.0), CANOPY_SUN);
    if reliefFade > 0.0 {
        hit = canopyRelief(uv + tiles.offsets[tiles.dominant], view, footprint);
        hit.shift *= reliefFade;
        hit.sun = mix(CANOPY_SUN, hit.sun, reliefFade);
    }
    let turf = turfAt(world.xz);
    let grass = grassSample(tiles, uv + hit.shift, dx.xz * toTile, dy.xz * toTile);
    let bladeDetail = 1.0 - smoothstep(0.025, 0.14, footprint);
    var normal = normalize(vec3<f32>(grass.normal.x * 0.72, grass.normal.z, -grass.normal.y * 0.72));
    var base = grass.colour * turfClumps(world.xz, footprint) * turf.tint;

    let onPitch = surface != 3u;
    let lean = select(0.0, turf.lean, onPitch);
    let crossLean = select(0.0, mowingCross(world.z), onPitch);
    let stripe = mowingStripe(view, lean, crossLean);
    // Surround apron turf is cut shorter and reads slightly darker so the playing pitch frames cleanly.
    let apronScale = select(0.84, 1.0, onPitch);
    base *= (1.0 + stripe) * apronScale;
    // The leaning canopy also faces the sun differently: tilt the shading normal with the blades.
    normal = normalize(normal + vec3<f32>(crossLean * 0.11, 0.0, lean * 0.10));

    // Studs open the sward tuft by tuft: wear follows the clumps and shows first where the canopy is low.
    let wearNoise = 0.35 + 1.15 * turf.scuff + 0.38 * (0.48 - grass.properties.b) * bladeDetail;
    let wear = clamp(turf.wear * wearNoise, 0.0, 0.76);
    // Warm worn sandy-loam and crushed dry thatch read authentically in goalmouths and around penalty spots.
    let soilTone = mix(vec3<f32>(0.178, 0.138, 0.072), vec3<f32>(0.258, 0.204, 0.114), turf.scuff);
    base = mix(base, soilTone, wear);

    let paintDistance = pitchPaintDistance(world.xz);
    let filterWidth = paintFilterWidth(world.xz, paintDistance, dx.xz, dy.xz, footprint);
    // The sprayer's edge lands on separate blades, using fine blade-scale jitter up close (no blobby lobes).
    let lineDetail = 1.0 - smoothstep(0.015, 0.18, footprint);
    var edgeVariation = 0.0;
    if lineDetail > 0.0 && abs(paintDistance) < filterWidth + 0.025 {
        edgeVariation = ((materialNoise(world.xz * 220.0) - 0.5) * 0.014 + (materialNoise(world.xz * 85.0) - 0.5) * 0.006) * lineDetail;
    }
    // Integrating the narrow stroke preserves subpixel paint instead of fattening far-away lines.
    let inner = smoothstep(-filterWidth, filterWidth, paintDistance + PITCH_HALF_STROKE + PITCH_HALF_STROKE);
    let outer = smoothstep(-filterWidth, filterWidth, paintDistance + edgeVariation);
    let nearestSpot = vec2<f32>(PITCH_HALF_LENGTH - PITCH_PENALTY_SPOT_DISTANCE, 0.0);
    let spotDistance = min(length(world.xz), distance(vec2<f32>(abs(world.x), world.z), nearestSpot)) - PITCH_SPOT_RADIUS + edgeVariation * 0.8;
    let spotWidth = max(footprint * 0.65, 0.0005);
    let spotCoverage = 1.0 - smoothstep(-spotWidth, spotWidth, spotDistance);
    let paint = max(clamp(inner - outer, 0.0, 1.0), spotCoverage);
    // Paint sits on upper blades, leaving darker thatch/green crevices between tufts in extreme close-up so
    // the underlying floor never looks like a solid white plaster slab beneath the 3D blades.
    let nearZone = 1.0 - smoothstep(0.0025, 0.012, footprint);
    let tuftPorosity = materialNoise(world.xz * 26.0) * 0.6 + materialNoise(world.xz * 78.0) * 0.4;
    let creviceFloor = mix(PAINT_GAP_COVER * 0.78, 0.12, nearZone);
    let reached = mix(creviceFloor, 1.0, smoothstep(0.10, 0.48, grass.properties.b)) * mix(0.84, 1.0, smoothstep(0.25, 0.78, tuftPorosity));
    let coat = reached * (0.88 + 0.12 * turf.coat) * (1.0 - 0.55 * wear) * mix(1.0, 0.62, nearZone);
    let wetChalk = mix(1.0, 0.80, camera.weather.z);
    let pigment = PAINT_PIGMENT * wetChalk * (0.84 + 0.16 * grass.properties.r / 0.53);
    base = mix(base, min(pigment, vec3<f32>(0.80)), paint * coat);
    // Blades leaning away expose their smoother waxy cuticle; rain darkens turf and softens micro-roughness cleanly.
    let wetPatch = materialNoise(world.xz * 0.24 + vec2<f32>(4.2, -9.1)) * 0.65 + materialNoise(world.xz * 1.45 - vec2<f32>(3.1, 7.4)) * 0.35;
    let rainRough = mix(0.56, 0.68, smoothstep(0.22, 0.78, wetPatch));
    let stripeRoughness = clamp(grass.properties.g - stripe * 0.28 + wear * 0.14, 0.72, 0.98);
    let dryRough = mix(stripeRoughness, 0.92, paint);
    let wetRough = mix(rainRough, 0.64, paint);
    let roughness = mix(dryRough, wetRough, camera.weather.z);
    // Wet blades darken and deepen in saturation; pooled/trampled wet patches darken a touch more.
    let wetDark = mix(WET_TURF_DARK * 0.92, WET_TURF_DARK * 1.06, wetPatch);
    base *= mix(1.0, wetDark, camera.weather.z);
    let contact = soleContact(world);
    let ao = mix(0.42, 1.0, grass.properties.r) * openToSky(world) * mix(0.38, 1.0, contact);
    // Paint fills the small gaps that would shade a bare sward.
    let visibility = turfVisibility(world, turf.sun) * mix(hit.sun, 1.0, 0.5 * paint) * contact;
    return shadeCanopy(base, normal, world, roughness, ao, visibility, 1.0 - paint);
}

// Grass is a canopy of thin translucent blades, not an opaque plastic sheet. On top of the shared PBR response:
// - translucency: looking towards the sun, light passes through the blades and they glow yellow-green;
// - hotspot: with the sun behind the viewer the blades hide their own shadows and the canopy brightens;
// - grazing shift: at low angles we see blade sides instead of soil gaps, lighter and a little yellower;
// - cuticle sheen: the waxy blade surface adds a soft grazing highlight, tinted by the leaf it passes through.
// - wet rain sheen: during rain, water film reflects sky and stadium floodlights across damp blades.
// `canopy` fades the effects out under paint, which coats the blades flat.
fn shadeCanopy(baseIn: vec3<f32>, normal: vec3<f32>, world: vec3<f32>, roughness: f32, ao: f32, visibility: f32, canopy: f32) -> vec3<f32> {
    let light = camera.sunAndEnvironment.xyz;
    let view = normalize(camera.position.xyz - world);
    let nv = clamp(dot(normal, view), 0.0, 1.0);
    let sideView = pow(1.0 - nv, 2.0) * canopy;
    let base = mix(baseIn, baseIn * vec3<f32>(1.18, 1.16, 0.92), sideView * 0.55);
    var radiance = shadeMaterial(base, normal, world, roughness, 0.0, ao, visibility, OPEN_AIR);
    let sun = camera.sunRadiance.rgb * visibility;
    let back = pow(clamp(dot(-view, light), 0.0, 1.0), 4.0);
    let transmitted = base * vec3<f32>(0.85, 1.15, 0.45) * sun * back * (0.10 + 0.25 * sideView) * canopy;
    let hotspot = pow(clamp(dot(view, light), 0.0, 1.0), 12.0) * 0.18 * canopy;
    let sheen = pow(1.0 - nv, 5.0) * 0.035 * canopy;
    radiance += transmitted + base * sun * max(dot(normal, light), 0.0) * hotspot / 3.14159265359;
    radiance += vec3<f32>(0.90, 1.0, 0.78) * sheen * (sun * 0.25 + camera.sunAndEnvironment.w * 0.2);
    // Rain water film: unmistakable floodlit broadcast wet sheen with organic damp-patch contrast and specular
    // glinting toward the stadium towers, without sharp mowing-tile speckle.
    let wetness = camera.weather.z;
    if wetness > 0.01 {
        let dampPatch = materialNoise(world.xz * 0.14 + vec2<f32>(4.2, -9.1)) * 0.60 + materialNoise(world.xz * 0.68 - vec2<f32>(3.1, 7.4)) * 0.40;
        let wetNormal = normalize(mix(vec3<f32>(0.0, 1.0, 0.0), normal, 0.045));
        let wetNv = clamp(dot(wetNormal, view), 0.0, 1.0);
        let fresnel = 0.08 + 0.92 * pow(1.0 - wetNv, 2.6);
        let refl = reflect(-view, wetNormal);
        let skySpec = environmentLight(refl, 2) * camera.sunAndEnvironment.w;
        var floodSpec = vec3<f32>(0.0);
        if camera.weather.x > 0.01 {
            var lamps = FAR_LAMPS;
            let wetExp = mix(6.0, 16.0, smoothstep(0.20, 0.78, 1.0 - dampPatch));
            for (var i = 0; i < 3; i += 1) {
                let lDir = normalize(lamps[i]);
                let hVec = normalize(lDir + view);
                floodSpec += vec3<f32>(0.84, 0.94, 1.0) * pow(max(dot(wetNormal, hVec), 0.0), wetExp) * 0.28;
            }
            let mainHalf = normalize(light + view);
            floodSpec += vec3<f32>(0.90, 0.96, 1.0) * pow(max(dot(wetNormal, mainHalf), 0.0), wetExp) * 0.34 * visibility;
            floodSpec *= camera.weather.x;
        }
        let puddleMask = mix(0.22, 1.15, smoothstep(0.18, 0.76, 1.0 - dampPatch));
        radiance += wetness * fresnel * puddleMask * (skySpec * 0.95 + floodSpec * 1.35) * ao;
    }
    return radiance;
}
