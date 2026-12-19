struct PitchOverlayUniform {
    viewProjection: mat4x4<f32>,
    homeColor: vec4<f32>,
    awayColor: vec4<f32>,
    pitchMeta: vec4<f32>, // x = halfLength, y = halfWidth, z = opacity, w = 0
};

@group(0) @binding(0) var<uniform> overlay: PitchOverlayUniform;
@group(0) @binding(1) var fieldTex: texture_2d<f32>;
@group(0) @binding(2) var fieldSampler: sampler;

struct VertexOut {
    @builtin(position) clip: vec4<f32>,
    @location(0) uv: vec2<f32>,
};

@vertex
fn vs_main(@builtin(vertex_index) vid: u32) -> VertexOut {
    var corners = array<vec2<f32>, 6>(
        vec2<f32>(0.0, 0.0),
        vec2<f32>(1.0, 0.0),
        vec2<f32>(1.0, 1.0),
        vec2<f32>(0.0, 0.0),
        vec2<f32>(1.0, 1.0),
        vec2<f32>(0.0, 1.0)
    );

    let uv = corners[vid];
    let worldX = (uv.x * 2.0 - 1.0) * overlay.pitchMeta.x;
    let pitchY = (uv.y * 2.0 - 1.0) * overlay.pitchMeta.y;
    let worldPos = vec4<f32>(worldX, 0.04, -pitchY, 1.0);

    var out: VertexOut;
    out.clip = overlay.viewProjection * worldPos;
    out.uv = uv;
    return out;
}

@fragment
fn fs_main(input: VertexOut) -> @location(0) vec4<f32> {
    let field = textureSampleLevel(fieldTex, fieldSampler, input.uv, 0.0);
    let pHome = field.r;
    let contested = field.b;
    let density = field.a;

    let blend = smoothstep(0.35, 0.65, pHome);
    var rgb = mix(overlay.awayColor.rgb, overlay.homeColor.rgb, blend);

    let amber = vec3<f32>(0.96, 0.72, 0.22);
    rgb = mix(rgb, amber, clamp(contested * 0.35, 0.0, 0.35));

    let contour = 1.0 - smoothstep(0.0, 0.035, abs(pHome - 0.5));
    rgb = mix(rgb, vec3<f32>(0.98, 0.99, 1.0), contour * 0.55);

    let edgeX = smoothstep(0.0, 0.04, input.uv.x) * smoothstep(0.0, 0.04, 1.0 - input.uv.x);
    let edgeY = smoothstep(0.0, 0.04, input.uv.y) * smoothstep(0.0, 0.04, 1.0 - input.uv.y);
    let edgeFade = edgeX * edgeY;

    let alpha = clamp((0.18 + 0.22 * density + 0.16 * contour) * edgeFade * overlay.pitchMeta.z, 0.0, 0.52);
    return vec4<f32>(rgb * alpha, alpha);
}
