fn environmentUv(direction: vec3<f32>) -> vec2<f32> {
    return vec2<f32>(atan2(direction.z, direction.x) / 6.28318530718 + 0.5, acos(clamp(direction.y, -1.0, 1.0)) / 3.14159265359);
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

fn groundBounce(radiance: vec3<f32>, downward: f32, neutral: f32, gain: f32) -> vec3<f32> {
    return mix(radiance, vec3<f32>(dot(radiance, LUMINANCE)), neutral * downward) * mix(1.0, gain, downward);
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
    let direct = (diffuse + specular) * camera.sunRadiance.rgb * nl * visibility;

    let reflection = reflect(-view, normal);
    let uv = environmentUv(reflection);
    let level = filteredRoughness * 5.0;
    let lower = i32(floor(level));
    let upper = min(lower + 1, 5);
    let sampled = mix(textureSampleLevel(environmentMap, environmentSampler, uv, lower, 0.0).rgb,
                       textureSampleLevel(environmentMap, environmentSampler, uv, upper, 0.0).rgb, fract(level));
    let bounce = textureSampleLevel(environmentMap, environmentSampler, environmentUv(normal), 6, 0.0).rgb;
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
    // Subtle stadium aerial perspective separates far stands and upper roofs from foreground players.
    let dist = length(camera.position.xyz - world);
    let haze = smoothstep(48.0, 240.0, dist) * mix(0.06, 0.14, bowl);
    if haze > 0.001 {
        let horizonDir = normalize(vec3<f32>(-view.x, max(-view.y, 0.06), -view.z));
        let skyHaze = textureSampleLevel(environmentMap, environmentSampler, environmentUv(horizonDir), 5, 0.0).rgb * camera.sunAndEnvironment.w;
        colour = mix(colour, skyHaze, haze);
    }
    return colour;
}
