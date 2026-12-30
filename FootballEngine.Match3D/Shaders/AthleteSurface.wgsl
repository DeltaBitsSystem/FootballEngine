// How far each colour of light softens the relief, runs past the terminator, and shifts the sky's share.
const SKIN_SOFTEN: vec3<f32> = vec3<f32>(0.22, 0.08, 0.02);
const SKIN_WRAP: vec3<f32> = vec3<f32>(0.32, 0.11, 0.045);
const SKIN_WARMTH: vec3<f32> = vec3<f32>(0.55, 0.08, -0.14);
// Physically calibrated dual-lobe epidermal oil sheen: natural sculptural cheek/brow highlight without plastic glare.
const SKIN_FILM: f32 = 0.064;
const SKIN_FILM_ROUGHNESS: f32 = 0.44;
const SKIN_RIM_SCATTER: f32 = 0.042;
// Skin is a mesh of cells a third of a millimetre apart, far below what the atlas can hold. Close cameras get them from
// noise fixed to the body; they fade out before a pixel is as wide as a cell.
const SKIN_CELLS: f32 = 2650.0;
const SKIN_CELL_SLOPE: f32 = 0.108;

fn cellHash(cell: vec3<i32>) -> f32 {
    var h = u32(cell.x) * 73856093u ^ u32(cell.y) * 19349663u ^ u32(cell.z) * 83492791u;
    h = (h ^ (h >> 13u)) * 1274126177u;
    return f32((h ^ (h >> 16u)) & 0xffffu) / 65535.0;
}

// Smooth value noise: its gradient, then its value.
fn cellField(at: vec3<f32>) -> vec4<f32> {
    let cell = floor(at);
    let f = at - cell;
    let u = f * f * (3.0 - 2.0 * f);
    let du = 6.0 * f * (1.0 - f);
    let i = vec3<i32>(cell);
    let a = cellHash(i);
    let b = cellHash(i + vec3<i32>(1, 0, 0));
    let c = cellHash(i + vec3<i32>(0, 1, 0));
    let d = cellHash(i + vec3<i32>(1, 1, 0));
    let e = cellHash(i + vec3<i32>(0, 0, 1));
    let g = cellHash(i + vec3<i32>(1, 0, 1));
    let h = cellHash(i + vec3<i32>(0, 1, 1));
    let k = cellHash(i + vec3<i32>(1, 1, 1));
    let slope = du * vec3<f32>(
        mix(mix(b - a, d - c, u.y), mix(g - e, k - h, u.y), u.z),
        mix(mix(c - a, d - b, u.x), mix(h - e, k - g, u.x), u.z),
        mix(mix(e - a, g - b, u.x), mix(h - c, k - d, u.x), u.y));
    return vec4<f32>(slope, mix(mix(mix(a, b, u.x), mix(c, d, u.x), u.y), mix(mix(e, g, u.x), mix(h, k, u.x), u.y), u.z));
}

fn cellSlope(at: vec3<f32>) -> vec3<f32> {
    return cellField(at).xyz;
}

fn skinCells(normal: vec3<f32>, bind: vec3<f32>, footprint: f32) -> vec3<f32> {
    let share = 1.0 - smoothstep(0.25, 0.8, footprint * SKIN_CELLS);
    if share <= 0.0 {
        return normal;
    }
    let slope = (cellSlope(bind * SKIN_CELLS) + 0.6 * cellSlope(bind * SKIN_CELLS * 0.43 + 17.0)) * SKIN_CELL_SLOPE * share;
    return normalize(normal - slope + normal * dot(slope, normal));
}

// A match shirt is an open polyester knit: rows of loops about two millimetres apart, each row half a loop off the last.
// The atlas cannot hold them, so close cameras draw them from the texture coordinates, which run with the grain.
const KNIT_LOOPS: f32 = 3200.0;
const KNIT_SLOPE: f32 = 0.13;
const KNIT_SHADE: f32 = 0.055;

// Slope of the loops in the texture's axes, then how deep the point lies between them, 0 to 1.
fn knit(uv: vec2<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> vec3<f32> {
    let footprint = max(length(duvdx), length(duvdy)) * KNIT_LOOPS;
    // Fade strictly below the Nyquist band so close-up jerseys show fine mesh without diagonal corduroy moire.
    let share = 1.0 - smoothstep(0.08, 0.22, footprint);
    if share <= 0.0 {
        return vec3<f32>(0.0);
    }
    let at = uv * KNIT_LOOPS * 3.14159265359;
    let across = vec2<f32>(sin(at.x), cos(at.x));
    let along = vec2<f32>(sin(at.y), cos(at.y));
    return vec3<f32>(-across.x * along.y * KNIT_SLOPE, -across.y * along.x * KNIT_SLOPE, 0.5 - 0.5 * across.y * along.y) * share;
}

// Folds a pose puts into cloth. `bend` is the turn between the bones under this point, about the axes of the unposed
// body: a bend creases the cloth across itself, a twist creases it along the pull, one way or the other.
const CREASE_SIZE: f32 = 19.0;
const CREASE_SLOPE: f32 = 0.62;
const CREASE_FULL: f32 = 0.9;

// One family of folds, long along `run`: the slope of their relief, then how deep the point lies between them.
fn creaseField(bind: vec3<f32>, run: vec3<f32>, seed: f32) -> vec4<f32> {
    let at = (bind - run * dot(bind, run) * 0.80) * CREASE_SIZE + seed;
    let field = cellField(at);
    let wave = field.w * 2.0 - 1.0;
    // A fold is a narrow rounded ridge between wide flanks, not a wave.
    let near = sqrt(wave * wave + 0.05);
    let slope = -2.0 * wave / near * field.xyz;
    return vec4<f32>(slope - run * dot(slope, run) * 0.80, min(near, 1.0));
}

fn creases(bind: vec3<f32>, bend: vec3<f32>, footprint: f32) -> vec4<f32> {
    let share = 1.0 - smoothstep(0.3, 0.9, footprint * CREASE_SIZE);
    let across = min((abs(bend.x) + 0.7 * abs(bend.z)) / CREASE_FULL, 1.0) * share;
    let pulled = clamp(bend.y / CREASE_FULL, -1.0, 1.0) * share;
    var sum = vec4<f32>(0.0);
    if across > 0.03 {
        sum += creaseField(bind, vec3<f32>(0.995, 0.0995, 0.0), 3.7) * across;
    }
    if abs(pulled) > 0.03 {
        // The pull runs round the trunk, so its slant flips between chest and back.
        let round = select(-1.0, 1.0, bind.z > 0.0) * sign(pulled);
        sum += creaseField(bind, vec3<f32>(0.6 * round, 0.8, 0.0), 11.3) * abs(pulled);
    }
    return vec4<f32>(sum.xyz * CREASE_SLOPE, min(sum.w, 1.0));
}

// texelAlpha is the atlas alpha: for eyes, how open the lid leaves the globe.
fn shadeAthlete(base: vec3<f32>, normal: vec3<f32>, geometricNormal: vec3<f32>, world: vec3<f32>, roughness: f32, material: u32, texelAlpha: f32, ao: f32) -> vec3<f32> {
    let visibility = sunlightVisibility(world, geometricNormal);
    let textile = material == ATHLETE_JERSEY || material == ATHLETE_SHORTS || material == ATHLETE_SOCKS || material == ATHLETE_TRIM;
    // The knit's own variation comes from the atlas, which moves with the cloth. The floor keeps sunlit polyester from
    // glaring like a coated sheet, and keeps human skin organic rather than latex-smooth.
    let skinFloor = select(roughness, max(roughness, 0.48), material == ATHLETE_SKIN);
    let surfaceRoughness = select(skinFloor, clamp(roughness, 0.64, 0.96), textile);
    var radiance = shadeMaterial(base, normal, world, surfaceRoughness, 0.0, ao, visibility, OPEN_AIR);
    let view = normalize(camera.position.xyz - world);
    let nv = max(dot(normal, view), 0.0);
    let nl = max(dot(normal, camera.sunAndEnvironment.xyz), 0.0);
    let ambient = environmentLight(normal, 6) * camera.sunAndEnvironment.w * ao;
    if textile {
        // A restrained grazing fibre lobe distinguishes cloth without bleaching the teams' kit colours.
        let sheen = pow(1.0 - nv, 4.0) * 0.14;
        let tint = mix(vec3<f32>(1.0), base / max(max(base.r, base.g), max(base.b, 0.001)), 0.6);
        radiance = radiance * (1.0 - sheen) + tint * sheen * (ambient + camera.sunRadiance.rgb * nl * visibility);
    } else if material == ATHLETE_SKIN {
        // Light enters skin and comes out a little further on, red furthest: red sees a softer relief than blue and
        // runs past the edge of the shade. This trades the plain diffuse for that one, so a body gains no light by it.
        let sun = camera.sunAndEnvironment.xyz;
        let facing = vec3<f32>(dot(normalize(mix(normal, geometricNormal, SKIN_SOFTEN.r)), sun),
                               dot(normalize(mix(normal, geometricNormal, SKIN_SOFTEN.g)), sun),
                               dot(normalize(mix(normal, geometricNormal, SKIN_SOFTEN.b)), sun));
        let spread = pow(clamp((facing + SKIN_WRAP) / (1.0 + SKIN_WRAP), vec3<f32>(0.0), vec3<f32>(1.0)), 1.0 + SKIN_WRAP);
        radiance = radiance + base * (spread - nl) * camera.sunRadiance.rgb * visibility / 3.14159265359;
        // The share of the sky's light that scatters comes back red-shifted, so skin in the shade of a blue sky stays
        // warm instead of turning grey.
        radiance = radiance + base * SKIN_WARMTH * ambient * dressHeader(6u).w;
        // Sweat and oil lie over the skin as a restrained second micro-lobe, filtered against distant sparkle.
        // Attenuate on downward-facing surfaces (under-chin) and lower-luminance skin so neither shows waxy hotspots.
        let skinLum = dot(base, vec3<f32>(0.2126, 0.7152, 0.0722));
        let halfVec = normalize(sun + view);
        let nh = max(dot(normal, halfVec), 0.0);
        let filmRough = specularRoughness(SKIN_FILM_ROUGHNESS, normal);
        let film = filmRough * filmRough;
        let lobe = film * film / (3.14159265359 * pow(nh * nh * (film * film - 1.0) + 1.0, 2.0));
        let grazing = 0.022 + 0.978 * pow(1.0 - max(dot(view, halfVec), 0.0), 5.0);
        let upward = smoothstep(-0.35, 0.20, normal.y);
        let filmScale = mix(0.68, 0.85, smoothstep(0.03, 0.25, skinLum)) * upward;
        radiance = radiance + SKIN_FILM * filmScale * lobe * grazing * 0.24 * nl * visibility * camera.sunRadiance.rgb;
        // Warm umber bounce + subtle broad grazing plane modeling keeps deep melanin faces sculptural and alive in daylight.
        let darkFactor = 1.0 - smoothstep(0.02, 0.16, skinLum);
        let darkLift = darkFactor * 0.34;
        radiance = radiance + base * vec3<f32>(1.18, 0.96, 0.80) * ambient * darkLift;
        let darkGrazing = pow(1.0 - nv, 2.6) * darkFactor * 0.055 * upward;
        radiance = radiance + (base * 1.45 + vec3<f32>(0.035, 0.022, 0.015)) * darkGrazing * (ambient + camera.sunRadiance.rgb * 0.35);
        // Subtle grazing subsurface scatter softens silhouettes on ears, deltoids, quads and calves under stadium sun.
        let rim = pow(1.0 - nv, 4.0) * SKIN_RIM_SCATTER * (0.30 + 0.70 * visibility) * upward;
        radiance = radiance + base * vec3<f32>(1.20, 0.74, 0.52) * rim * (ambient + camera.sunRadiance.rgb * 0.32);
    } else if material == ATHLETE_HAIR {
        // Dual-lobe hair shading: a restrained cuticle highlight following the locks plus a pigment-tinted internal
        // scatter lobe. Edge-on card silhouettes roll off via smoothstep(0.05, 0.35, nv) so tilted black afro/curly
        // cards never flash into bright silver-white foil shards.
        let sun = camera.sunAndEnvironment.xyz;
        let halfVec = normalize(sun + view);
        let hairLum = dot(base, vec3<f32>(0.2126, 0.7152, 0.0722));
        let crown = mix(1.0, dressHeader(DRESS_HAIR).y, smoothstep(0.45, 0.88, geometricNormal.y));
        let cardEdge = smoothstep(0.04, 0.32, nv);
        // Primary R lobe: neutral-warm anisotropic sheen so blonde, brown and black strands read as silky hair, not clay.
        let primarySpec = pow(max(dot(normal, halfVec), 0.0), 28.0) * mix(0.038, 0.145, smoothstep(0.01, 0.30, hairLum));
        // Secondary TRT lobe: tinted by the actual hair pigment (never normalized white) for warm depth across curls.
        let secondaryTint = mix(base * 1.75 + vec3<f32>(0.016, 0.012, 0.009), base * 1.38, smoothstep(0.02, 0.25, hairLum));
        let sheen = pow(1.0 - nv, 2.8) * cardEdge * dressHeader(DRESS_HAIR).x * crown;
        radiance = radiance + secondaryTint * sheen * (ambient * 0.85 + camera.sunRadiance.rgb * nl * visibility)
            + vec3<f32>(1.0, 0.96, 0.90) * primarySpec * nl * visibility * crown * cardEdge * camera.sunRadiance.rgb;
    } else if material == ATHLETE_EYES {
        // The cornea is a wet clear coat (roughness ~0.03) over the painted eye: place a crisp 2-3 px stadium sky
        // catchlight inside the visible iris reflection cone and avoid crushing it with upper-lid alpha on the open globe.
        let corneaN = normalize(mix(geometricNormal, normal, 0.15));
        let reflection = reflect(-view, corneaN);
        let coat = 0.055 + 0.945 * pow(1.0 - max(dot(corneaN, view), 0.0), 5.0);
        let sky = environmentLight(reflection, 0) * camera.sunAndEnvironment.w;
        let glint = pow(max(dot(reflection, camera.sunAndEnvironment.xyz), 0.0), 140.0) * 26.0 * visibility;
        let up = vec3<f32>(0.0, 1.0, 0.0);
        let side = normalize(cross(up, view) + vec3<f32>(1e-4, 0.0, 0.0));
        // Primary upper-side sky-dome catchlight (~14 deg off view, right on the open upper-outer iris) + soft bounce.
        let skyKey = normalize(view * 0.965 + up * 0.195 + side * 0.175);
        let skyFill = normalize(view * 0.945 - up * 0.240 - side * 0.215);
        let keyDot = smoothstep(0.962, 0.988, dot(reflection, skyKey)) * 5.2;
        let keyHalo = smoothstep(0.925, 0.975, dot(reflection, skyKey)) * 0.45;
        let fillDot = smoothstep(0.948, 0.986, dot(reflection, skyFill)) * 0.65;
        let skyTint = environmentLight(up, 5) * camera.sunAndEnvironment.w;
        let openCornea = smoothstep(0.05, 0.35, texelAlpha);
        let catchlight = (keyDot + keyHalo + fillDot) * (vec3<f32>(0.94, 0.97, 1.0) * 0.80 + skyTint * 0.45);
        radiance = radiance + openCornea * (coat * (sky * 1.45 + camera.sunRadiance.rgb * glint) + catchlight);
    }
    return radiance;
}
