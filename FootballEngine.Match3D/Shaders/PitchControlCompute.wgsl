struct PitchControlParams {
    gridSize: vec2<u32>,
    pitchHalf: vec2<f32>,
    counts: vec4<u32>, // x = actorCount
    actors: array<vec4<f32>, 44>, // 2 vec4s per actor: (posX, posY, velX, velY), (isHome, maxSpeed, active, 0)
};

@group(0) @binding(0) var<uniform> params: PitchControlParams;
@group(0) @binding(1) var outField: texture_storage_2d<rgba8unorm, write>;

@compute @workgroup_size(8, 8, 1)
fn cs_main(@builtin(global_invocation_id) gid: vec3<u32>) {
    if (gid.x >= params.gridSize.x || gid.y >= params.gridSize.y) {
        return;
    }

    let u = (f32(gid.x) + 0.5) / f32(params.gridSize.x);
    let v = (f32(gid.y) + 0.5) / f32(params.gridSize.y);
    let cell = vec2<f32>(
        (u * 2.0 - 1.0) * params.pitchHalf.x,
        (v * 2.0 - 1.0) * params.pitchHalf.y
    );

    var homeSum = 0.0;
    var awaySum = 0.0;
    let count = min(params.counts.x, 22u);

    for (var i = 0u; i < count; i = i + 1u) {
        let pv = params.actors[i * 2u];
        let info = params.actors[i * 2u + 1u];
        if (info.z > 0.5) {
            let projected = pv.xy + pv.zw * 0.25;
            let dist = length(cell - projected);
            let t = 0.25 + dist / max(info.y, 5.8);
            let w = exp(-t / 0.48);
            if (info.x > 0.5) {
                homeSum = homeSum + w;
            } else {
                awaySum = awaySum + w;
            }
        }
    }

    let total = homeSum + awaySum + 0.0001;
    let pHome = homeSum / total;
    let pAway = awaySum / total;
    let contested = 4.0 * pHome * pAway * clamp(total * 0.55, 0.0, 1.0);
    let density = clamp(total * 0.45, 0.0, 1.0);

    textureStore(outField, vec2<i32>(gid.xy), vec4<f32>(pHome, pAway, contested, density));
}
