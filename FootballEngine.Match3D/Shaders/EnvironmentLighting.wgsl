fn environmentUv(direction: vec3<f32>) -> vec2<f32> {
    // Polynomials within a third of a milliradian: every lit pixel asks two or three times, and the exact functions
    // cost more than reading the map.
    let side = abs(direction.xz);
    let t = min(side.x, side.y) / max(max(side.x, side.y), 0.000001);
    let q = t * t;
    var azimuth = ((-0.0464964749 * q + 0.15931422) * q - 0.327622764) * q * t + t;
    azimuth = select(azimuth, 1.57079632679 - azimuth, side.y > side.x);
    azimuth = select(azimuth, 3.14159265359 - azimuth, direction.x < 0.0);
    azimuth = select(azimuth, -azimuth, direction.z < 0.0);
    let height = min(abs(direction.y), 1.0);
    var polar = sqrt(1.0 - height) * (1.5707288 + height * (-0.2121144 + height * (0.0742610 - 0.0187293 * height)));
    polar = select(polar, 3.14159265359 - polar, direction.y < 0.0);
    return vec2<f32>(azimuth / 6.28318530718 + 0.5, polar / 3.14159265359);
}

// The environment's ground is all turf; inside a ground, downward faces also see concrete, seats and stands,
// whose bounce is grey and several times brighter than grass. Without this every soffit and roof underside is a
// dark olive hole and galvanised steel mirrors a lawn.
const BOWL_NEUTRAL: f32 = 0.92;
const BOWL_GAIN: f32 = 2.1;
// Athletes and the ball stand on sunlit turf in the open: lifting their undersides erases jaw, sole and contact.
const OPEN_NEUTRAL: f32 = 0.75;
const OPEN_AIR: f32 = 0.0;
const IN_BOWL: f32 = 1.0;
// In shade the clear sky's blue meets light bounced off sunlit turf, stands and people, and a broadcast camera is
// balanced between the two. The map holds only the sky, which alone turns white posts and lines cyan.
const SHADE_NEUTRAL: f32 = 0.80;
// The same bounce, as energy: shaded turf keeps its colour instead of falling to black.
const SHADE_GAIN: f32 = 1.70;
const LUMINANCE: vec3<f32> = vec3<f32>(0.2126, 0.7152, 0.0722);

// What the authored clear day becomes under cloud or after dark. The map keeps giving the shape of the light, sky above
// and lit ground below; the weather decides its colour and strength.
const CLOUD_TINT: vec3<f32> = vec3<f32>(0.95, 1.0, 1.05);
// After dark nothing but the glow of the city comes from above, while the lit pitch and stands still throw light up.
const NIGHT_ABOVE: vec3<f32> = vec3<f32>(0.050, 0.062, 0.090);
const NIGHT_AROUND: vec3<f32> = vec3<f32>(0.15, 0.17, 0.19);

fn weathered(day: vec3<f32>, up: f32) -> vec3<f32> {
    let level = dot(day, LUMINANCE);
    let light = mix(day, level * CLOUD_TINT, camera.weather.y);
    return mix(light, level * mix(NIGHT_AROUND, NIGHT_ABOVE, smoothstep(-0.05, 0.45, up)), camera.weather.x);
}

fn environmentLight(direction: vec3<f32>, level: i32) -> vec3<f32> {
    return environmentAt(environmentUv(direction), direction.y, level);
}

fn environmentAt(uv: vec2<f32>, up: f32, level: i32) -> vec3<f32> {
    // The sun and the clouds of the map must not show in a polished surface once they are gone from the sky.
    let softest = select(level, max(level, 4), camera.weather.x + camera.weather.y > 0.5);
    return weathered(textureSampleLevel(environmentMap, environmentSampler, uv, softest, 0.0).rgb, up);
}

// The corner lamps besides the one that casts the sharp shadows (MatchSky.fs), as directions towards them.
const FAR_LAMPS = array<vec3<f32>, 3>(
    vec3<f32>(0.62017, 0.62017, 0.48013),
    vec3<f32>(-0.62017, 0.62017, -0.48013),
    vec3<f32>(0.62017, 0.62017, -0.48013));
// Lamps are aimed at the grass: past the touchline their light falls away, and the people in the stands get its edge.
const LAMP_POOL: vec2<f32> = vec2<f32>(56.0, 38.0);
const LAMP_FALL: f32 = 20.0;
const LAMP_STANDS: f32 = 0.07;
const LAMP_STREET: f32 = 0.02;

fn lampReach(world: vec3<f32>) -> f32 {
    let beyond = length(max(abs(world.xz) - LAMP_POOL, vec2<f32>(0.0)));
    let stands = mix(1.0, LAMP_STANDS, smoothstep(0.0, LAMP_FALL, beyond));
    return mix(stands, LAMP_STREET, smoothstep(LAMP_FALL * 1.6, LAMP_FALL * 2.6, beyond));
}

fn groundBounce(radiance: vec3<f32>, downward: f32, neutral: f32, gain: f32) -> vec3<f32> {
    return mix(radiance, vec3<f32>(dot(radiance, LUMINANCE)), neutral * downward) * mix(1.0, gain, downward);
}

// Three more lamps, each with the soft shadow of the men who stand in its way.
fn lampsOver(base: vec3<f32>, normal: vec3<f32>, view: vec3<f32>, world: vec3<f32>, alpha2: f32, k: f32, nv: f32, f0: vec3<f32>, metallic: f32) -> vec3<f32> {
    var lamps = FAR_LAMPS;
    var sum = vec3<f32>(0.0);
    var open = vec3<f32>(1.0);
    if world.y < 0.06 {
        open = lampsOpen(world);
    }
    for (var index = 0; index < 3; index += 1) {
        let light = lamps[index];
        let nl = dot(normal, light);
        if nl <= 0.0 {
            continue;
        }
        let halfVector = normalize(light + view);
        let nh = max(dot(normal, halfVector), 0.0);
        let vh = max(dot(view, halfVector), 0.0);
        let distribution = alpha2 / max(3.14159265359 * pow(nh * nh * (alpha2 - 1.0) + 1.0, 2.0), 0.000001);
        let geometry = (nl / max(nl * (1.0 - k) + k, 0.001)) * (nv / (nv * (1.0 - k) + k));
        let fresnel = f0 + (vec3<f32>(1.0) - f0) * pow(1.0 - vh, 5.0);
        let response = base * (vec3<f32>(1.0) - fresnel) * (1.0 - metallic) / 3.14159265359
            + distribution * geometry * fresnel / max(4.0 * nl * nv, 0.001);
        sum += response * nl * open[index];
    }
    return sum * camera.sunRadiance.rgb * lampReach(world);
}

fn shadeMaterial(base: vec3<f32>, normal: vec3<f32>, world: vec3<f32>, roughness: f32, metallic: f32, ao: f32, visibility: f32, bowl: f32) -> vec3<f32> {
    let light = camera.sunAndEnvironment.xyz;
    let view = normalize(camera.position.xyz - world);
    let halfVector = normalize(light + view);
    let nl = max(dot(normal, light), 0.0);
    let nv = max(dot(normal, view), 0.001);
    let nh = max(dot(normal, halfVector), 0.0);
    let vh = max(dot(view, halfVector), 0.0);
    // Unresolved normal variation must broaden the highlight rather than sparkle as the camera moves.
    let normalDx = dpdx(normal);
    let normalDy = dpdy(normal);
    let variance = 0.5 * (dot(normalDx, normalDx) + dot(normalDy, normalDy));
    let alpha2 = clamp(pow(roughness, 4.0) + min(variance, 0.18), 0.0001, 1.0);
    let filteredRoughness = sqrt(sqrt(alpha2));
    let distribution = alpha2 / max(3.14159265359 * pow(nh * nh * (alpha2 - 1.0) + 1.0, 2.0), 0.000001);
    let k = pow(filteredRoughness + 1.0, 2.0) / 8.0;
    let geometry = (nl / max(nl * (1.0 - k) + k, 0.001)) * (nv / (nv * (1.0 - k) + k));
    let f0 = mix(vec3<f32>(0.04), base, metallic);
    let fresnel = f0 + (vec3<f32>(1.0) - f0) * pow(1.0 - vh, 5.0);
    let specular = distribution * geometry * fresnel / max(4.0 * nl * nv, 0.001);
    let diffuse = base * (vec3<f32>(1.0) - fresnel) * (1.0 - metallic) / 3.14159265359;
    var direct = (diffuse + specular) * camera.sunRadiance.rgb * nl * visibility;
    if camera.weather.x > 0.5 {
        direct += lampsOver(base, normal, view, world, alpha2, k, nv, f0, metallic);
    }

    let reflection = reflect(-view, normal);
    let level = filteredRoughness * 5.0;
    let lower = i32(floor(level));
    let upper = min(lower + 1, 5);
    let mirrored = environmentUv(reflection);
    let sampled = mix(environmentAt(mirrored, reflection.y, lower), environmentAt(mirrored, reflection.y, upper), fract(level));
    let bounce = environmentLight(normal, 6);
    let irradianceOverPi = groundBounce(bounce, clamp(-normal.y, 0.0, 1.0), mix(OPEN_NEUTRAL, BOWL_NEUTRAL, bowl), mix(1.0, BOWL_GAIN, bowl));
    // A polished surface really does mirror the turf; a brushed one gathers the whole bowl.
    let radiance = groundBounce(sampled, bowl * clamp(-reflection.y, 0.0, 1.0) * smoothstep(0.15, 0.45, filteredRoughness), BOWL_NEUTRAL, BOWL_GAIN);
    // The sampler wraps U for the panorama's azimuth. The table must stop at its edge texel centres, or head-on
    // views blend in the grazing column and shine as a bright disc.
    let halfTexel = 0.5 / vec2<f32>(textureDimensions(environmentBrdf));
    let lookup = clamp(vec2<f32>(nv, filteredRoughness), halfTexel, vec2<f32>(1.0) - halfTexel);
    let integratedBrdf = textureSampleLevel(environmentBrdf, environmentSampler, lookup, 0.0).rg;
    let grazing = max(vec3<f32>(1.0 - filteredRoughness), f0);
    let environmentFresnel = f0 + (grazing - f0) * pow(1.0 - nv, 5.0);
    // Faces turned from the sun are as shaded as faces under a roof, so both lose the cast; only the latter gain fill.
    let sunlit = visibility * smoothstep(0.0, 0.25, nl);
    let skyFill = mix(irradianceOverPi, vec3<f32>(dot(irradianceOverPi, LUMINANCE)), SHADE_NEUTRAL * (1.0 - sunlit)) * mix(SHADE_GAIN, 1.0, visibility);
    let diffuseIbl = skyFill * base * (vec3<f32>(1.0) - environmentFresnel) * (1.0 - metallic);
    let specularIbl = radiance * (f0 * integratedBrdf.x + integratedBrdf.y);
    // Cavity AO attenuates diffuse light; grazing reflections need view/roughness-aware specular occlusion.
    let specularOcclusion = clamp(pow(nv + ao, exp2(-16.0 * filteredRoughness - 1.0)) - 1.0 + ao, 0.0, 1.0);
    var colour = direct + (diffuseIbl * ao + specularIbl * specularOcclusion) * camera.sunAndEnvironment.w;
    return hazed(colour, world, view, bowl);
}

// Share of the light a rough cloth throws back as a highlight, seen from the front.
const MATTE_SHEEN: f32 = 0.025;

// `shadeMaterial` for cloth and skin too small in the picture to show a highlight's shape.
fn shadeMatte(base: vec3<f32>, normal: vec3<f32>, world: vec3<f32>, ao: f32, visibility: f32) -> vec3<f32> {
    let light = camera.sunAndEnvironment.xyz;
    let nl = max(dot(normal, light), 0.0);
    let reflected = base * (1.0 - MATTE_SHEEN) + MATTE_SHEEN;
    var direct = nl * visibility;
    if camera.weather.x > 0.5 {
        var lamps = FAR_LAMPS;
        let reach = lampReach(world);
        for (var index = 0; index < 3; index += 1) {
            direct += max(dot(normal, lamps[index]), 0.0) * reach;
        }
    }
    let sky = groundBounce(environmentLight(normal, 6), clamp(-normal.y, 0.0, 1.0), OPEN_NEUTRAL, 1.0);
    let sunlit = visibility * smoothstep(0.0, 0.25, nl);
    let fill = mix(sky, vec3<f32>(dot(sky, LUMINANCE)), SHADE_NEUTRAL * (1.0 - sunlit)) * mix(SHADE_GAIN, 1.0, visibility);
    let colour = reflected * (direct * camera.sunRadiance.rgb / 3.14159265359 + fill * ao * camera.sunAndEnvironment.w);
    return hazed(colour, world, normalize(camera.position.xyz - world), OPEN_AIR);
}

// Subtle stadium aerial perspective separates far stands and upper roofs from foreground players.
fn hazed(lit: vec3<f32>, world: vec3<f32>, view: vec3<f32>, bowl: f32) -> vec3<f32> {
    var colour = lit;
    let dist = length(camera.position.xyz - world);
    let haze = smoothstep(48.0, 240.0, dist) * mix(0.06, 0.14, bowl);
    if haze > 0.001 {
        let horizonDir = normalize(vec3<f32>(-view.x, max(-view.y, 0.06), -view.z));
        let skyHaze = environmentLight(horizonDir, 5) * camera.sunAndEnvironment.w;
        colour = mix(colour, skyHaze, haze);
    }
    return colour;
}
