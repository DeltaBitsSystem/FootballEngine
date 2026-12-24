struct SkyVertexOutput {
    @builtin(position) clip: vec4<f32>,
    @location(0) ndc: vec2<f32>,
}

@vertex fn skyVs(@builtin(vertex_index) vertex: u32) -> SkyVertexOutput {
    let coordinate = vec2<f32>(f32((vertex << 1u) & 2u), f32(vertex & 2u)) * 2.0 - vec2<f32>(1.0);
    var output: SkyVertexOutput;
    // Reversed depth puts the far plane at 0; the sky is drawn there, behind everything.
    output.clip = vec4<f32>(coordinate, 0.0, 1.0);
    output.ndc = coordinate;
    return output;
}

@fragment fn skyFs(input: SkyVertexOutput) -> @location(0) vec4<f32> {
    let far = camera.inverseViewProjection * vec4<f32>(input.ndc, 0.0, 1.0);
    let direction = normalize(far.xyz / far.w - camera.position.xyz);
    // Visible sky and material IBL share the same scene-linear environment, exposure and display transform.
    var radiance = textureSampleLevel(skyMap, environmentSampler, environmentUv(direction), 0.0).rgb;
    // Rain cloud is one even sheet, darker overhead, where it is thickest.
    let drift = materialNoise(direction.xz / max(direction.y + 0.25, 0.05) * 2.3) - 0.5;
    let sheet = CLOUD_TINT * mix(0.40, 0.26, smoothstep(0.0, 0.7, direction.y)) * (1.0 + 0.16 * drift);
    radiance = mix(radiance, sheet, camera.weather.y);
    let glow = exp(-max(direction.y, 0.0) * 7.0);
    let dark = vec3<f32>(0.0045, 0.0065, 0.0125) * mix(1.0, 1.7, camera.weather.y) + vec3<f32>(0.040, 0.036, 0.034) * glow;
    radiance = mix(radiance, dark, camera.weather.x);
    return vec4<f32>(radiance * camera.sunAndEnvironment.w, 1.0);
}
