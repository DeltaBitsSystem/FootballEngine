struct GrassVertexOutput {
    @builtin(position) clip: vec4<f32>,
    @location(0) world: vec3<f32>,
    @location(1) height: f32,
    // How much of a full stand grows here.
    @location(2) density: f32,
    @location(3) bladeNormal: vec3<f32>,
    @location(4) tint: f32,
    @location(5) @interpolate(flat) root: vec2<f32>,
}

// Dual-ring world-anchored instanced grass inside the 224x224 (50,176) instance budget, 3 two-segment arched
// flat-mowed ryegrass ribbons (4 triangles / 12 vertices each = 36 verts) per cell:
// - True 2-segment parabolic bend (t = 0 -> 0.5 -> 1.0) so close-up blades curve organically instead of straight planks.
// - Wide blunt-mowed perennial ryegrass ribbons (2.8..4.0 mm base, 66% mowed top width) covering the floor smoothly.
// - Extends onto the surrounding pitch apron (apronScale 0.84) so corner-flag and touchline close-ups stay lush.
const GRASS_HERO_GRID: u32 = 112u;
const GRASS_HERO_COUNT: u32 = 112u * 112u;
const GRASS_HERO_CELL: f32 = 0.0155;
const GRASS_HERO_RADIUS: f32 = 0.86;
const GRASS_OUTER_GRID: u32 = 192u;
const GRASS_OUTER_COUNT: u32 = 192u * 192u;
const GRASS_OUTER_CELL: f32 = 0.052;
const GRASS_OUTER_RADIUS: f32 = 4.95;
const BLADE_GLOSS: f32 = 1.55;
const BLADE_TRANSMIT: f32 = 0.22;
// Blades shade each other's stems, the less the thinner they stand. The gain gives back what that takes, so that a stand
// of them is as bright as the turf around.
const STEM_SHADE: vec2<f32> = vec2<f32>(0.82, 0.42);
const BLADE_GAIN: f32 = 1.22;

@vertex fn grassVs(@builtin(vertex_index) vertex: u32, @builtin(instance_index) instance: u32) -> GrassVertexOutput {
    var output: GrassVertexOutput;
    let ballPos = camera.rootTransforms[22][3].xyz;
    let camPos = camera.position.xyz;
    // Skip sub-pixel 3D blades from high aerial/broadcast cameras while keeping full detail on all pitch-level cameras.
    if camPos.y > 14.0 {
        output.clip = vec4<f32>(2.0, 2.0, 2.0, 1.0);
        return output;
    }
    let forward = normalize(vec3<f32>(camera.viewProjection[0][2], camera.viewProjection[1][2], camera.viewProjection[2][2]) + vec3<f32>(1e-5, 0.0, 0.0));
    let camGround = camPos.xz + forward.xz * clamp(camPos.y * 1.4, 2.5, 8.0);
    let nearBall = distance(camPos.xz, ballPos.xz) < 8.5;
    let focus = select(camGround, ballPos.xz, nearBall);

    let isHero = instance < GRASS_HERO_COUNT;
    let outerIdx = instance - GRASS_HERO_COUNT;
    if !isHero && outerIdx >= GRASS_OUTER_COUNT {
        output.clip = vec4<f32>(2.0, 2.0, 2.0, 1.0);
        return output;
    }

    let grid = select(GRASS_OUTER_GRID, GRASS_HERO_GRID, isHero);
    let idx = select(outerIdx, instance, isHero);
    let cellSize = select(GRASS_OUTER_CELL, GRASS_HERO_CELL, isHero);
    let radius = select(GRASS_OUTER_RADIUS, GRASS_HERO_RADIUS, isHero);
    let half = i32(grid / 2u);
    let cell = vec2<i32>(i32(idx % grid), i32(idx / grid)) + vec2<i32>(floor(focus / cellSize)) - vec2<i32>(half);
    // 3 arched 2-segment mowed-ribbon blades per cell, 4 triangles (12 vertices) per blade.
    let blade = vertex / 12u;
    let ringSalt = select(997, 0, isHero);
    let seed = cell + vec2<i32>(i32(blade) * 71 + ringSalt, i32(blade) * 113 - ringSalt);
    let jitter = vec2<f32>(materialHash(seed), materialHash(seed + vec2<i32>(19, 37)));
    let root = (vec2<f32>(cell) + jitter) * cellSize;
    let angle = materialHash(seed + vec2<i32>(7, 5)) * 6.28318530718;
    let across = vec2<f32>(cos(angle), sin(angle));

    let onApron = abs(root.x) > PITCH_HALF_LENGTH || abs(root.y) > PITCH_HALF_WIDTH;
    let paintDist = pitchPaintDistance(root);
    let sprayEdge = (materialHash(seed + vec2<i32>(61, 89)) - 0.5) * 0.018;
    let onPaint = (paintDist + sprayEdge) < 0.0;
    // Water-based spray paint keeps blades near full height (93%) and full width so chalked turf interlocks cleanly.
    let paintHeight = select(1.0, 0.93, onPaint);
    let apronHeight = select(1.0, 0.78, onApron);

    // Physical ball cradling: compress blades strictly under the contact footprint (< 7.2 cm), while surrounding
    // blades (7.2..15 cm) arch up cleanly around the ball's lower silhouette.
    let fromBall = root - ballPos.xz;
    let ballDist = length(fromBall);
    let ballLow = 1.0 - smoothstep(0.0, 0.14, max(ballPos.y - BALL_RADIUS, 0.0));
    let underBall = (1.0 - smoothstep(0.038, 0.074, ballDist)) * ballLow;
    let cradleRing = smoothstep(0.058, 0.095, ballDist) * (1.0 - smoothstep(0.115, 0.165, ballDist)) * ballLow;

    // Clear and gently splay blades around the 4 corner flag sockets so grass never clips through the rubber collar.
    let nearestCorner = vec2<f32>(
        select(-PITCH_HALF_LENGTH, PITCH_HALF_LENGTH, root.x >= 0.0),
        select(-PITCH_HALF_WIDTH, PITCH_HALF_WIDTH, root.y >= 0.0),
    );
    let fromCorner = root - nearestCorner;
    let cornerDist = length(fromCorner);
    let cornerClear = smoothstep(0.028, 0.048, cornerDist);
    let cornerSplay = (1.0 - smoothstep(0.028, 0.075, cornerDist)) * cornerClear;

    let baseH = select(0.018, 0.0155, isHero) + materialHash(seed + vec2<i32>(43, 11)) * select(0.013, 0.0115, isHero);
    let height = baseH * paintHeight * apronHeight * cornerClear * (1.0 - 0.78 * underBall) * (1.0 + 0.14 * cradleRing);
    // Physically accurate perennial ryegrass ribbon width (2.8..4.0 mm base), ensuring >= 3 px width at macro zoom.
    let width = select(0.0032, 0.0028, isHero) + materialHash(seed + vec2<i32>(3, 23)) * select(0.0014, 0.0012, isHero);

    // 2-segment arched ribbon quad (4 triangles = 12 verts): width tapers gently from 1.00 -> 0.86 -> 0.66 (blunt mowed top).
    var coordinates = array<vec2<f32>, 12>(
        // Lower segment (t: 0.0 -> 0.5)
        vec2<f32>(-0.50, 0.0), vec2<f32>(0.50, 0.0), vec2<f32>(0.43, 0.5),
        vec2<f32>(-0.50, 0.0), vec2<f32>(0.43, 0.5), vec2<f32>(-0.43, 0.5),
        // Upper segment (t: 0.5 -> 1.0, retaining 66% flat-mowed cut top width)
        vec2<f32>(-0.43, 0.5), vec2<f32>(0.43, 0.5), vec2<f32>(0.33, 1.0),
        vec2<f32>(-0.43, 0.5), vec2<f32>(0.33, 1.0), vec2<f32>(-0.33, 1.0)
    );
    let coordinate = coordinates[vertex % 12u];
    let lean = select(mowingLean(root), 0.0, onApron);
    let time = camera.position.w;
    let gust = sin(dot(root, vec2<f32>(0.21, 0.13)) - time * 1.3) * 0.5 + 0.5;
    let flutter = sin(time * (5.0 + jitter.x * 3.0) + jitter.y * 6.283) * 0.25;
    let t = coordinate.y;

    // Arc-length-preserving parabolic arch: t^2 bends the upper segment smoothly outward from an upright lower stem.
    let pushDir = select(vec2<f32>(0.0), normalize(fromBall), ballDist > 0.002);
    let cornerPushDir = select(vec2<f32>(0.0), normalize(fromCorner), cornerDist > 0.002);
    let pushOut = pushDir * (0.0045 * underBall + 0.0030 * cradleRing) + cornerPushDir * (0.0065 * cornerSplay);
    let splayMag = 0.0045 + 0.0075 * materialHash(seed + vec2<i32>(53, 17));
    let splay = vec2<f32>(cos(angle + 0.7), sin(angle + 0.7)) * splayMag;
    var rawBend = splay + vec2<f32>((gust * 0.8 + flutter) * 0.0035, lean * 0.0070) + pushOut;
    let maxBend = height * 0.56;
    let bendLen = length(rawBend);
    if bendLen > maxBend && bendLen > 1e-5 {
        rawBend *= maxBend / bendLen;
    }
    let bendRatio = length(rawBend) / max(height, 0.002);
    let rise = height * t * (1.0 - 0.22 * bendRatio * bendRatio * t * t);
    let xz = root + across * coordinate.x * width + rawBend * (t * t);

    output.world = vec3<f32>(xz.x, 0.001 + rise, xz.y);
    output.clip = camera.viewProjection * vec4<f32>(output.world, 1.0);
    output.height = t;
    let dist = distance(root, focus);
    // The stand thins out blade by blade: fading them all at one distance drew a ring on the pitch.
    var cov = 1.0 - smoothstep(radius * 0.45, radius, dist);
    if !isHero {
        cov *= smoothstep(GRASS_HERO_RADIUS * 0.55, GRASS_HERO_RADIUS * 0.98, dist);
    }
    output.density = cov;
    // Tip normal tilts along the arch so upper bent leaves catch overhead sky and sun naturally.
    let archTilt = vec3<f32>(rawBend.x, 0.0, rawBend.y) * (16.0 * t);
    output.bladeNormal = normalize(vec3<f32>(-across.y, 0.52 + 0.35 * t, across.x) + archTilt);
    output.root = root;
    output.tint = materialHash(seed + vec2<i32>(29, 31));
    if abs(root.x) > PITCH_HALF_LENGTH + 4.0 || abs(root.y) > PITCH_HALF_WIDTH + 4.0 || cov <= max(materialHash(seed + vec2<i32>(83, 41)), 0.01) {
        output.clip = vec4<f32>(2.0, 2.0, 2.0, 1.0);
    }
    return output;
}

@fragment fn grassFs(input: GrassVertexOutput, @builtin(front_facing) front: bool) -> @location(0) vec4<f32> {
    let footprint = max(length(dpdx(input.world)), length(dpdy(input.world)));
    let uv = input.root * vec2<f32>(1.0, -1.0) / PITCH_GRASS_TILE;
    let tuft = textureSampleLevel(turfColour, surfaceSampler, uv, 5.0).rgb;
    let turf = turfAt(input.root);
    let onApron = abs(input.root.x) > PITCH_HALF_LENGTH || abs(input.root.y) > PITCH_HALF_WIDTH;
    let apronScale = select(1.0, 0.84, onApron);
    let stripe = select(mowingStripe(normalize(camera.position.xyz - input.world), turf.lean, mowingCross(input.root.y)), 0.0, onApron);
    var base = tuft * turfClumps(input.root, footprint) * turf.tint * (1.0 + stripe) * BLADE_GAIN * apronScale * mix(0.76, 1.24, input.tint);
    base = mix(base, base * vec3<f32>(1.14, 1.08, 0.72), input.height * input.height * input.tint * 0.55);
    let normal = select(-input.bladeNormal, input.bladeNormal, front);
    base *= mix(1.0, WET_TURF_DARK, camera.weather.z);
    // Soft overspray feathering across wide arched blades: upper 55-65% dusted white over olive-green lower stems.
    let paintRoot = pitchPaintDistance(input.root);
    let sprayEdge = (input.tint - 0.5) * 0.018;
    let chalkMask = 1.0 - smoothstep(-0.012, 0.012, paintRoot + sprayEdge);
    if chalkMask > 0.01 {
        let coat = smoothstep(0.18, 0.62, input.height) * mix(0.80, 0.95, input.tint) * chalkMask;
        let wetChalk = mix(1.0, 0.82, camera.weather.z);
        base = mix(base, PAINT_PIGMENT * wetChalk * mix(0.88, 0.98, input.tint), coat);
    }
    let contact = soleContact(input.world);
    let rootAo = mix(mix(mix(STEM_SHADE.x, STEM_SHADE.y, input.density), 1.0, input.height), mix(0.58, 1.0, input.height), chalkMask);
    let ao = rootAo * openToSky(input.world) * mix(0.45, 1.0, contact);
    let visibility = turfVisibility(input.world, turf.sun) * contact;
    let bladeRough = mix(0.74, mix(0.42, 0.54, input.tint), camera.weather.z);
    let shadeNormal = normalize(normal * mix(0.28, 0.16, chalkMask) + vec3<f32>(0.0, 1.0, 0.0));
    var radiance = shadeCanopy(base, shadeNormal, input.world, mix(bladeRough, mix(0.90, 0.54, camera.weather.z), chalkMask), ao, visibility, mix(1.0, 0.25, chalkMask));
    if chalkMask < 0.5 {
        let light = camera.sunAndEnvironment.xyz;
        let view = normalize(camera.position.xyz - input.world);
        let sun = camera.sunRadiance.rgb * visibility;
        let leaf = normalize(input.bladeNormal + vec3<f32>(0.0, 0.55 * input.height + 0.5 * (input.tint - 0.5), 0.0));
        let half = normalize(light + view);
        let glint = pow(abs(dot(leaf, half)), 48.0) * (0.04 + 0.96 * pow(1.0 - clamp(dot(view, half), 0.0, 1.0), 5.0));
        let through = abs(dot(leaf, light)) * select(0.0, 1.0, dot(leaf, light) * dot(leaf, view) < 0.0);
        radiance += sun * input.height * (1.0 - chalkMask) * (glint * BLADE_GLOSS + base * vec3<f32>(1.10, 1.22, 0.42) * through * BLADE_TRANSMIT);
    }
    return vec4<f32>(radiance, 1.0 - smoothstep(0.014, 0.036, footprint));
}
