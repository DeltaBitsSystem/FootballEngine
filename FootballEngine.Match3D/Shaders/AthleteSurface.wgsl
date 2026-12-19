// texelAlpha is the atlas alpha: for eyes, how open the lid leaves the globe.
fn shadeAthlete(base: vec3<f32>, normal: vec3<f32>, geometricNormal: vec3<f32>, world: vec3<f32>, roughness: f32, material: u32, texelAlpha: f32) -> vec3<f32> {
    let visibility = sunlightVisibility(world, geometricNormal);
    let textile = material == ATHLETE_JERSEY || material == ATHLETE_SHORTS || material == ATHLETE_SOCKS;
    // Subtle micro-weave variation on knitted polyester kits so close-up fabrics do not read as smooth plastic.
    let weave = sin(world.x * 260.0) * sin(world.y * 260.0) * 0.035;
    let surfaceRoughness = select(roughness, clamp(max(roughness, 0.74) + weave, 0.68, 0.96), textile);
    var radiance = shadeMaterial(base, normal, world, surfaceRoughness, 0.0, 1.0, visibility, OPEN_AIR);
    let view = normalize(camera.position.xyz - world);
    let nv = max(dot(normal, view), 0.0);
    let nl = max(dot(normal, camera.sunAndEnvironment.xyz), 0.0);
    let ambient = textureSampleLevel(environmentMap, environmentSampler, environmentUv(normal), 6, 0.0).rgb * camera.sunAndEnvironment.w;
    if textile {
        // A restrained grazing fibre lobe distinguishes cloth without bleaching the teams' kit colours.
        let sheen = pow(1.0 - nv, 5.0) * 0.065;
        let tint = mix(vec3<f32>(1.0), base / max(max(base.r, base.g), max(base.b, 0.001)), 0.6);
        radiance = radiance * (1.0 - sheen) + tint * sheen * (ambient + camera.sunRadiance.rgb * nl * visibility);
    } else if material == ATHLETE_SKIN {
        // This bounded wrap approximates diffusion; it is not screen-space SSS or light through the whole body. The
        // pack's scatter share of sun and sky comes back red-shifted, so skin in the shade of a blue sky stays warm
        // instead of turning grey.
        let scatter = dressHeader(6u).w;
        let wrapped = clamp((dot(normal, camera.sunAndEnvironment.xyz) + 0.25) / 1.25, 0.0, 1.0);
        let diffused = camera.sunRadiance.rgb * wrapped * visibility + ambient;
        radiance = radiance * (1.0 - scatter) + base * vec3<f32>(1.0, 0.55, 0.36) * diffused * scatter;
    } else if material == ATHLETE_HAIR {
        // Fibres catch light at grazing angles; the highlight follows the locks in the normal map, so even black hair
        // shows its texture instead of reading as a matte cap.
        // The crown faces the sun and, from a pitch-side camera, always grazes the view: at full strength its sheen
        // outshone dark hair and read as bare scalp.
        let crown = mix(1.0, dressHeader(8u).y, smoothstep(0.4, 0.85, geometricNormal.y));
        let sheen = pow(1.0 - nv, 3.0) * dressHeader(8u).x * crown;
        let tint = mix(vec3<f32>(1.0), base / max(max(base.r, base.g), max(base.b, 0.001)), 0.5);
        radiance = radiance + tint * sheen * (ambient + camera.sunRadiance.rgb * nl * visibility);
    } else if material == ATHLETE_EYES {
        // The cornea is a wet clear coat over the painted eye: it mirrors the sky and the sun sharply wherever the lid
        // leaves the globe open. The smooth globe normal keeps the catch light a clean point instead of a smear.
        let reflection = reflect(-view, geometricNormal);
        let coat = 0.02 + 0.98 * pow(1.0 - max(dot(geometricNormal, view), 0.0), 5.0);
        let sky = textureSampleLevel(environmentMap, environmentSampler, environmentUv(reflection), 0, 0.0).rgb * camera.sunAndEnvironment.w;
        let glint = pow(max(dot(reflection, camera.sunAndEnvironment.xyz), 0.0), 900.0) * 40.0 * visibility;
        radiance = radiance + texelAlpha * coat * (sky + camera.sunRadiance.rgb * glint);
    }
    return radiance;
}
