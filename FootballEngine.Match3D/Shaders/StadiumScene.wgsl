@group(0) @binding(0) var<uniform> camera: Camera;
@group(0) @binding(1) var<storage, read> joints: array<mat4x4<f32>>;
@group(0) @binding(2) var athleteAlbedo: texture_2d<f32>;
@group(0) @binding(3) var athleteDetail: texture_2d<f32>;
@group(0) @binding(4) var athleteSampler: sampler;
@group(0) @binding(5) var turfColour: texture_2d<f32>;
@group(0) @binding(6) var turfRelief: texture_2d<f32>;
@group(0) @binding(7) var turfSurface: texture_2d<f32>;
@group(0) @binding(8) var surfaceSampler: sampler;
@group(0) @binding(9) var environmentMap: texture_2d_array<f32>;
@group(0) @binding(10) var environmentBrdf: texture_2d<f32>;
@group(0) @binding(11) var environmentSampler: sampler;
@group(0) @binding(12) var skyMap: texture_2d<f32>;
@group(0) @binding(13) var kitColour: texture_2d_array<f32>;
@group(0) @binding(14) var kitRelief: texture_2d_array<f32>;
@group(0) @binding(15) var kitSurface: texture_2d_array<f32>;
// Three vec4 per kit instance in layout space: (x, y, z, yaw degrees), (scale, board run), (tint, board panel).
@group(0) @binding(16) var<storage, read> kitInstances: array<vec4<f32>>;
// LED content: one layer per creative (BoardLayers), and the scoreboard's own screen.
@group(0) @binding(17) var boardStrips: texture_2d_array<f32>;
@group(0) @binding(18) var scoreboardContent: texture_2d<f32>;
// What each athlete wears and looks like (AthleteDress.fs): shared layout vectors, then DRESS_SLOT vectors per root.
@group(0) @binding(19) var<storage, read> athleteDress: array<vec4<f32>>;
// Each athlete's own body in the bind pose (AthleteShape.fs), one after another in palette order.
struct AthleteVertex {
    position: vec3<f32>,
    normal: u32,
}
@group(0) @binding(20) var<storage, read> athleteBodies: array<AthleteVertex>;
const KIT_INSTANCED: u32 = 0xffffffffu;
const CROWD_INSTANCED: u32 = 0xfffffffeu;
const KIT_FLAT: u32 = 32u;
const KIT_LED: u32 = 33u;
// Corner flag wind (Tools/AssetBench/briefs/corner_flag.features.md), in the piece's own metres. The post leans from
// its socket by FLAG_POST_LEAN at the top in a full gust; the cloth's free edge flutters by FLAG_WAVE, and its free
// corner sags by up to FLAG_DROOP as the gust drops, as light polyester does. Two waves run from the sleeve to the
// free edge, the second shorter and faster.
const FLAG_POST_HEIGHT: f32 = 1.55;
const FLAG_POST_LEAN: f32 = 0.04;
const FLAG_CLOTH_LENGTH: f32 = 0.45;
const FLAG_CLOTH_DROP: f32 = 0.35;
const FLAG_WAVE: f32 = 0.07;
const FLAG_DROOP: f32 = 0.09;
const FLAG_WAVES: vec2<f32> = vec2<f32>(1.6, 2.6);
const FLAG_WAVE_SPEED: vec2<f32> = vec2<f32>(7.0, 11.0);
const CROWD_SURFACE: u32 = 34u;
// The streets around the ground (StadiumDistrict.fs). Openings are shares of a window bay and a storey.
const FACADE: u32 = 35u;
const FOLIAGE: u32 = 36u;
const KIT_LAMP: u32 = 37u;
// Far past white, so the bloom gives a lit lamp its halo.
// It is multiplied by the lamp's own colour, which is how a dim room behind a doorway is lit by the same rule.
const LAMP_GLOW: vec3<f32> = vec3<f32>(46.0, 49.5, 54.0);
const WINDOW_GLOW: vec3<f32> = vec3<f32>(0.52, 0.36, 0.19);
const WINDOWS_LIT: f32 = 0.38;
const WINDOW_HALF: vec2<f32> = vec2<f32>(0.20, 0.25);
const WINDOW_FRAME: vec2<f32> = vec2<f32>(0.022, 0.024);
const SHOP_HALF: vec2<f32> = vec2<f32>(0.44, 0.40);
// Leaves gather in clumps of half a metre, and light finds its way between them.
const LEAF_CLUMP: f32 = 2.1;
const LEAF_FINE: f32 = 6.5;
const CROWD_FLOOR_LIGHT: f32 = 0.30;
// The relief is painted for the player's full mesh. On a reduced neck the hollow over a collarbone faced away from all
// light and read as a grey hole.
const CROWD_RELIEF: f32 = 0.3;
// Metres a pixel covers from which a spectator, by then under sixty pixels tall, is lit as plain cloth.
const CROWD_MATTE: f32 = 0.02;
const FOLD_OCCLUSION: f32 = 10.5;
const RIB_FADE_START = 0.11;
const RIB_FADE_END = 0.20;
const JOINT_COUNT: u32 = CHARACTER_JOINT_COUNT;
const OFFICIAL_FIRST: u32 = OFFICIAL_FIRST_ROOT;
const OFFICIAL_COUNT: u32 = OFFICIAL_ROOT_COUNT;
const OFFICIAL_PALETTE: u32 = OFFICIAL_PALETTE_SLOT;
const ROOT_COUNT: u32 = SCENE_ROOT_COUNT;
const DYNAMIC_SENTINEL: f32 = 100.0;

struct VertexInput {
    @location(0) position: vec3<f32>,
    @location(1) normal: vec3<f32>,
    @location(2) color: vec4<f32>,
    @location(3) uv: vec2<f32>,
    @location(4) rootIndex: u32,
    @location(5) joints: vec4<f32>,
    @location(6) weights: vec4<f32>,
    @location(7) surface: u32,
    @builtin(vertex_index) index: u32,
}

struct VertexOutput {
    @builtin(position) clipPosition: vec4<f32>,
    @location(0) normal: vec3<f32>,
    @location(1) color: vec4<f32>,
    @location(2) uv: vec2<f32>,
    @location(3) world: vec3<f32>,
    @location(4) @interpolate(flat) textured: u32,
    @location(5) @interpolate(flat) surface: u32,
    // Kit material parameters ride in the joint attribute, which unskinned geometry does not use.
    @location(6) @interpolate(flat) params: vec4<f32>,
    @location(7) @interpolate(flat) tint: vec3<f32>,
    // Metres along the LED run at this screen's left edge, and that run's panel length (BoardRuns).
    @location(8) @interpolate(flat) run: vec2<f32>,
    @location(9) @interpolate(flat) official: u32,
    // Athletes: the point on the unskinned body, where shirt patterns and numbers are laid out.
    @location(10) bind: vec3<f32>,
    // Athletes: how far the bones under this point have turned from each other, as an axis in the unposed body.
    @location(11) bend: vec3<f32>,
    // Unjittered current and previous clip positions for dynamic-actor velocity (w = 0 marks static geometry).
    @location(12) currClip: vec4<f32>,
    @location(13) prevClip: vec4<f32>,
}

// Kit pieces are authored glTF y-up; the layout places them in Blender's z-up frame exactly like the look-dev
// assembler (translate * rotate z * scale), and the renderer is y-up with layout +y mapped to -z.
fn kitRotate(b: vec3<f32>, yawDegrees: f32) -> vec3<f32> {
    let angle = radians(yawDegrees);
    let c = cos(angle);
    let s = sin(angle);
    return vec3<f32>(c * b.x - s * b.y, s * b.x + c * b.y, b.z);
}

struct Swayed {
    position: vec3<f32>,
    normal: vec3<f32>,
}

// Moves a corner flag in the wind, in glTF piece space (y up, the cloth along -z). Role 1 bends with the post; role 2
// is cloth, which also waves. Each flag takes its own phase from where it stands, so no two corners move in step.
fn flagWind(position: vec3<f32>, normal: vec3<f32>, uv: vec2<f32>, role: f32, place: vec3<f32>) -> Swayed {
    let time = camera.position.w;
    let phase = fract(sin(dot(place.xy, vec2<f32>(12.9898, 78.233))) * 43758.5453) * 6.28318530718;
    let gust = 0.6 + 0.4 * sin(time * 0.9 + phase) * sin(time * 0.37 + 1.3 * phase);
    // A flexible post bends with the square of height, so its foot stays planted in the socket.
    let rise = clamp(position.y / FLAG_POST_HEIGHT, 0.0, 1.2);
    let lean = FLAG_POST_LEAN * gust * rise * rise;
    var moved = position + vec3<f32>(0.25 * lean * sin(time * 1.7 + phase), 0.0, -lean);
    var bent = normal;
    if role > 1.5 {
        let along = uv.x * FLAG_CLOTH_LENGTH;
        // Held at the sleeve, free at the far edge; smooth C1 diagonal catenary folds radiating from top hoist
        // (uv.x=0, uv.y=1) toward bottom fly (uv.x=1, uv.y=0), plus lively out-of-phase edge whip.
        let reach = pow(uv.x, 1.10);
        let dReachDu = 1.10 * pow(max(uv.x, 0.001), 0.10);
        let k = 6.28318530718 * vec2<f32>(1.20, 2.35) / FLAG_CLOTH_LENGTH;
        let k3 = 6.28318530718 * 3.45 / FLAG_CLOTH_LENGTH;
        // Diagonal phase coupling tilts waves naturally from the supported top-hoist corner down across the fly.
        let a1 = k.x * along - FLAG_WAVE_SPEED.x * time + phase - (1.0 - uv.y) * 1.95;
        let a2 = k.y * along - FLAG_WAVE_SPEED.y * time + 1.9 * phase - (1.0 - uv.y) * 3.10;
        let a3 = k3 * along - 8.6 * time + 2.7 * phase + uv.y * 2.40;
        let flyWeight = uv.x * uv.x;
        let amplitude = FLAG_WAVE * 1.02 * gust;
        let wave = amplitude * (sin(a1) + 0.42 * sin(a2) + 0.22 * flyWeight * sin(a3));
        let dWaveDu = amplitude * (k.x * FLAG_CLOTH_LENGTH * cos(a1) + 0.42 * k.y * FLAG_CLOTH_LENGTH * cos(a2)
            + 0.22 * (2.0 * uv.x * sin(a3) + flyWeight * k3 * FLAG_CLOTH_LENGTH * cos(a3)));
        let dWaveDv = amplitude * (1.95 * cos(a1) + 0.42 * 3.10 * cos(a2) + 0.22 * 2.40 * flyWeight * cos(a3));
        let dispX = reach * wave;
        let dXdu = dReachDu * wave + reach * dWaveDu;
        let dXdv = reach * dWaveDv;
        // Soft natural droop + out-of-phase vertical fly-edge curve (never a sheared parallelogram or sharp dagger tip).
        let droopMag = FLAG_DROOP * 1.15 * (1.15 - 0.55 * gust);
        let softEdge = 0.72 + 0.28 * sin(uv.y * 3.14159265);
        let edgeWhipY = 0.016 * flyWeight * sin(a2 + 0.8);
        let dWhipYdu = 0.016 * (2.0 * uv.x * sin(a2 + 0.8) + flyWeight * k.y * FLAG_CLOTH_LENGTH * cos(a2 + 0.8));
        let dWhipYdv = 0.016 * flyWeight * 3.10 * cos(a2 + 0.8);
        let dispY = dispX * 0.20 - droopMag * uv.x * uv.x * softEdge + edgeWhipY;
        let dYdu = dXdu * 0.20 - droopMag * 2.0 * uv.x * softEdge + dWhipYdu;
        let dYdv = dXdv * 0.20 - droopMag * uv.x * uv.x * (0.28 * 3.14159265 * cos(uv.y * 3.14159265)) + dWhipYdv;
        // Organic horizontal curve along the free edge + length-preserving wave pullback so the fly edge curves softly.
        let flyCurve = 0.022 * flyWeight * sin(uv.y * 3.14159265 + 0.45 * sin(time * 2.3 + phase));
        let dFlyCurveDu = 0.044 * uv.x * sin(uv.y * 3.14159265 + 0.45 * sin(time * 2.3 + phase));
        let dFlyCurveDv = 0.022 * flyWeight * 3.14159265 * cos(uv.y * 3.14159265 + 0.45 * sin(time * 2.3 + phase));
        let dispZ = reach * (wave * wave) * (0.62 / FLAG_CLOTH_LENGTH) + droopMag * 0.28 * uv.x * uv.x + flyCurve;
        let dZdu = (dReachDu * wave * wave + reach * 2.0 * wave * dWaveDu) * (0.62 / FLAG_CLOTH_LENGTH) + droopMag * 0.56 * uv.x + dFlyCurveDu;
        let dZdv = (reach * 2.0 * wave * dWaveDv) * (0.62 / FLAG_CLOTH_LENGTH) + dFlyCurveDv;
        moved.x += dispX;
        moved.y += dispY;
        moved.z += dispZ;
        // True surface tangents in glTF piece space: cloth extends along -Z with uv.x and +Y with uv.y.
        let tU = vec3<f32>(dXdu, dYdu, -FLAG_CLOTH_LENGTH + dZdu);
        let tV = vec3<f32>(dXdv, FLAG_CLOTH_DROP + dYdv, dZdv);
        let side = select(-1.0, 1.0, normal.x >= 0.0);
        bent = normalize(cross(tV, tU)) * side;
    }
    return Swayed(moved, bent);
}

fn kitVertex(input: VertexInput, instance: u32) -> VertexOutput {
    var output: VertexOutput;
    let base = instance * 3u;
    let place = kitInstances[base];
    let scale = kitInstances[base + 1u].xyz;
    var piecePosition = input.position;
    var pieceNormal = input.normal;
    if input.surface == KIT_FLAT && input.joints.w > 0.5 {
        let swayed = flagWind(input.position, input.normal, input.uv, input.joints.w, place.xyz);
        piecePosition = swayed.position;
        pieceNormal = swayed.normal;
    }
    let placed = kitRotate(vec3<f32>(piecePosition.x * scale.x, -piecePosition.z * scale.y, piecePosition.y * scale.z), place.w) + place.xyz;
    // Normals take the inverse scale so stretched towers and tunnels keep perpendicular shading.
    let normal = kitRotate(vec3<f32>(pieceNormal.x / scale.x, -pieceNormal.z / scale.y, pieceNormal.y / scale.z), place.w);
    let world = vec3<f32>(placed.x, placed.z, -placed.y);
    output.clipPosition = camera.viewProjection * vec4<f32>(world, 1.0);
    output.normal = normalize(vec3<f32>(normal.x, normal.z, -normal.y));
    output.color = input.color;
    output.uv = input.uv;
    output.world = world;
    output.textured = 0u;
    output.surface = input.surface;
    output.params = input.joints;
    output.tint = kitInstances[base + 2u].rgb;
    output.run = vec2<f32>(kitInstances[base + 1u].w, kitInstances[base + 2u].w);
    if input.surface == KIT_LED {
        // A fascia module is stretched to its chord, so its screen is that much longer in metres.
        output.params.x *= scale.x;
    }
    output.bind = input.position;
    output.currClip = vec4<f32>(0.0);
    output.prevClip = vec4<f32>(0.0);
    return output;
}

fn crowdHash(id: u32, salt: u32) -> f32 {
    var h = (id ^ (salt * 2654435761u)) * 2246822519u;
    h = (h ^ (h >> 15u)) * 3266489917u;
    h = h ^ (h >> 16u);
    return f32(h & 0x00ffffffu) / 16777215.0;
}

const NET_CORD_ROUND: f32 = 0.9;

fn crowdVertex(input: VertexInput, instance: u32) -> VertexOutput {
    var output: VertexOutput;
    // Empty seats and mismatched variants are pre-partitioned out on CPU when building the stadium,
    // so every instance arriving here is an occupied spectator for this exact variant.
    let base = instance * 3u;
    let place = kitInstances[base];
    let h1 = crowdHash(instance, 2u);
    let h2 = crowdHash(instance, 3u);
    let h3 = crowdHash(instance, 4u);
    let h5 = crowdHash(instance, 6u);

    let widthScale = mix(0.93, 1.07, h1);
    let heightScale = mix(0.95, 1.05, h2);
    let yawJitter = (h3 - 0.5) * 16.0;
    let swayWeight = clamp((input.position.y - 0.45) / 0.85, 0.0, 1.0);
    let sway = sin(camera.boardPerimeter.z * 6.2831853 + h5 * 6.2831853) * 0.012 * swayWeight;

    let pos = vec3<f32>(
        input.position.x * widthScale + sway,
        input.position.y * heightScale,
        input.position.z * mix(0.96, 1.04, h1)
    );
    let yaw = place.w + yawJitter;
    let placed = kitRotate(vec3<f32>(pos.x, -pos.z, pos.y), yaw) + place.xyz;
    let normal = kitRotate(vec3<f32>(input.normal.x / widthScale, -input.normal.z, input.normal.y / heightScale), yaw);
    let world = vec3<f32>(placed.x, placed.z, -placed.y);

    output.clipPosition = camera.viewProjection * vec4<f32>(world, 1.0);
    output.normal = normalize(vec3<f32>(normal.x, normal.z, -normal.y));
    output.color = vec4<f32>(1.0);
    output.uv = input.uv;
    output.world = world;
    // textured = 2u samples the exact same 2K athleteAlbedo + athleteDetail atlas as the players on the pitch.
    output.textured = 2u;
    output.surface = input.surface;
    output.params = vec4<f32>(0.0);
    // Who sits here (StadiumGeometry.packedPerson): the step on the skin scale and on the hair colours, and the club.
    let person = u32(kitInstances[base + 2u].w + 0.5);
    let club = vec3<f32>(vec3<u32>(person >> 4u, person >> 10u, person >> 16u) & vec3<u32>(63u)) / 63.0;
    // Some wear the club's other shirt, the colour of the seats under them.
    output.tint = select(club * club, kitInstances[base + 2u].rgb, crowdHash(instance, 8u) < 0.4);
    output.run = vec2<f32>(kitInstances[base + 1u].w, f32(person & 15u));
    output.official = instance;
    output.bind = input.position;
    output.currClip = vec4<f32>(0.0);
    output.prevClip = vec4<f32>(0.0);
    return output;
}

fn octahedral(packed: vec2<f32>) -> vec3<f32> {
    let height = 1.0 - abs(packed.x) - abs(packed.y);
    let fold = max(-height, 0.0);
    return normalize(vec3<f32>(packed - select(vec2<f32>(-fold), vec2<f32>(fold), packed >= vec2<f32>(0.0)), height));
}

// Shepperd's branch-stable rotation matrix (orthonormal columns c0, c1, c2) to unit quaternion (x, y, z, w).
fn mat3ToQuat(c0: vec3<f32>, c1: vec3<f32>, c2: vec3<f32>) -> vec4<f32> {
    let trace = c0.x + c1.y + c2.z;
    var q: vec4<f32>;
    if trace > 0.0 {
        let s = sqrt(trace + 1.0) * 2.0;
        q = vec4<f32>((c1.z - c2.y) / s, (c2.x - c0.z) / s, (c0.y - c1.x) / s, 0.25 * s);
    } else if c0.x > c1.y && c0.x > c2.z {
        let s = sqrt(max(1.0 + c0.x - c1.y - c2.z, 1e-8)) * 2.0;
        q = vec4<f32>(0.25 * s, (c1.x + c0.y) / s, (c2.x + c0.z) / s, (c1.z - c2.y) / s);
    } else if c1.y > c2.z {
        let s = sqrt(max(1.0 + c1.y - c0.x - c2.z, 1e-8)) * 2.0;
        q = vec4<f32>((c1.x + c0.y) / s, 0.25 * s, (c2.y + c1.z) / s, (c2.x - c0.z) / s);
    } else {
        let s = sqrt(max(1.0 + c2.z - c0.x - c1.y, 1e-8)) * 2.0;
        q = vec4<f32>((c2.x + c0.z) / s, (c2.y + c1.z) / s, 0.25 * s, (c0.y - c1.x) / s);
    }
    return normalize(q);
}

fn quatRotate(q: vec4<f32>, v: vec3<f32>) -> vec3<f32> {
    return v + 2.0 * cross(q.xyz, cross(q.xyz, v) + q.w * v);
}

struct SkinnedPose {
    position: vec3<f32>,
    normal: vec3<f32>,
}

// Antipodality-corrected Dual-Quaternion Skinning (Kavan et al.) preserving the palette's uniform matrix scale.
// Eliminates elbow, wrist, shoulder and knee volume collapse ("candy-wrapper" pinching) under twist and bend.
fn skinAthleteDqs(base: u32, j: vec4<f32>, w: vec4<f32>, pos: vec3<f32>, nrm: vec3<f32>) -> SkinnedPose {
    var rSum = vec4<f32>(0.0);
    var dSum = vec4<f32>(0.0);
    var rRef = vec4<f32>(0.0, 0.0, 0.0, 1.0);
    var hasRef = false;
    var scaleSum = 0.0;
    var weightSum = 0.0;

    for (var i = 0u; i < 4u; i++) {
        let wi = w[i];
        if wi <= 1e-5 {
            continue;
        }
        let m = joints[base + u32(j[i])];
        let s = length(m[0].xyz);
        let invS = 1.0 / max(s, 1e-5);
        let c0 = m[0].xyz * invS;
        let c1 = m[1].xyz * invS;
        let c2 = m[2].xyz * invS;
        var qr = mat3ToQuat(c0, c1, c2);
        let t = m[3].xyz;
        var qd = vec4<f32>(
            0.5 * (t.x * qr.w + t.y * qr.z - t.z * qr.y),
            0.5 * (-t.x * qr.z + t.y * qr.w + t.z * qr.x),
            0.5 * (t.x * qr.y - t.y * qr.x + t.z * qr.w),
            0.5 * (-t.x * qr.x - t.y * qr.y - t.z * qr.z)
        );
        if !hasRef {
            rRef = qr;
            hasRef = true;
        } else if dot(qr, rRef) < 0.0 {
            qr = -qr;
            qd = -qd;
        }
        rSum += qr * wi;
        dSum += qd * wi;
        scaleSum += s * wi;
        weightSum += wi;
    }

    let len = max(length(rSum), 1e-6);
    let r = rSum / len;
    let d = dSum / len;
    let avgScale = scaleSum / max(weightSum, 1e-6);
    let trans = 2.0 * (d.xyz * r.w - r.xyz * d.w + cross(r.xyz, d.xyz));
    return SkinnedPose(quatRotate(r, pos * avgScale) + trans, normalize(quatRotate(r, nrm)));
}

// Relative rotation magnitude between a parent and child bone away from bind pose (0 in bind, 0.5 at 90 deg, 1 at 180 deg).
fn jointBend(base: u32, parentIdx: u32, childIdx: u32) -> f32 {
    let mp = joints[base + parentIdx];
    let mc = joints[base + childIdx];
    let invSp = 1.0 / max(length(mp[0].xyz), 1e-5);
    let invSc = 1.0 / max(length(mc[0].xyz), 1e-5);
    let trace = (dot(mp[0].xyz, mc[0].xyz) + dot(mp[1].xyz, mc[1].xyz) + dot(mp[2].xyz, mc[2].xyz)) * invSp * invSc;
    let cosTheta = clamp(0.5 * (trace - 1.0), -1.0, 1.0);
    return clamp(0.5 * (1.0 - cosTheta), 0.0, 1.0);
}

// Real-time Pose-Space Muscle Flexion (0..1) driven by live joint angles: biceps/brachioradialis on elbow bend,
// hamstrings on knee flexion, quadriceps on loaded extension, and gastrocnemius on ankle plantarflexion.
fn muscleFlexion(bind: vec3<f32>, base: u32) -> f32 {
    let leftSide = bind.x >= 0.0;
    let absX = abs(bind.x);
    var flex = 0.0;

    // Upper arm biceps & proximal brachioradialis flex when the elbow bends.
    if absX > 0.175 && bind.y > 1.06 && bind.y < 1.44 {
        let elbow = select(jointBend(base, JOINT_UPPER_ARM_R, JOINT_FOREARM_R),
                           jointBend(base, JOINT_UPPER_ARM_L, JOINT_FOREARM_L), leftSide);
        let bicepsZone = smoothstep(1.20, 1.32, bind.y) * (1.0 - smoothstep(1.37, 1.44, bind.y)) * smoothstep(-0.02, 0.04, bind.z);
        let foreZone = smoothstep(1.08, 1.17, bind.y) * (1.0 - smoothstep(1.22, 1.28, bind.y));
        flex = max(flex, smoothstep(0.06, 0.50, elbow) * max(bicepsZone, 0.7 * foreZone));
    }

    // Thigh quadriceps (loaded/extended) and hamstrings (flexed knee).
    if bind.y > 0.52 && bind.y < 0.90 && absX < 0.20 {
        let knee = select(jointBend(base, JOINT_THIGH_R, JOINT_SHIN_R),
                          jointBend(base, JOINT_THIGH_L, JOINT_SHIN_L), leftSide);
        let thighBand = smoothstep(0.54, 0.64, bind.y) * (1.0 - smoothstep(0.80, 0.90, bind.y));
        let quadFront = smoothstep(0.00, 0.06, bind.z) * thighBand;
        let hamBack = smoothstep(0.01, -0.04, bind.z) * thighBand;
        let quadLoad = smoothstep(0.02, 0.24, knee) * (1.0 - 0.45 * smoothstep(0.42, 0.85, knee));
        flex = max(flex, max(quadFront * quadLoad, hamBack * smoothstep(0.10, 0.55, knee)));
    }

    // Calf gastrocnemius pops during push-off / plantarflexion.
    if bind.y > 0.22 && bind.y < 0.47 && absX < 0.19 {
        let ankle = select(jointBend(base, JOINT_SHIN_R, JOINT_FOOT_R),
                           jointBend(base, JOINT_SHIN_L, JOINT_FOOT_L), leftSide);
        let calfBand = smoothstep(0.24, 0.34, bind.y) * (1.0 - smoothstep(0.41, 0.47, bind.y)) * smoothstep(0.02, -0.03, bind.z);
        flex = max(flex, calfBand * smoothstep(0.03, 0.32, ankle));
    }

    return clamp(flex, 0.0, 1.0);
}

// The turn of one bone against another, about the unposed body's axes. Its length is twice the angle's sine.
fn turnBetween(a: mat4x4<f32>, b: mat4x4<f32>) -> vec3<f32> {
    let m = transpose(mat3x3<f32>(a[0].xyz, a[1].xyz, a[2].xyz)) * mat3x3<f32>(b[0].xyz, b[1].xyz, b[2].xyz);
    return vec3<f32>(m[1].z - m[2].y, m[2].x - m[0].z, m[0].y - m[1].x);
}

fn bendUnder(input: VertexInput, base: u32) -> vec3<f32> {
    // Bones are compared in palette order, so neighbouring vertices agree on the sign whichever carries more weight.
    var sum = vec3<f32>(0.0);
    for (var i = 0u; i < 3u; i++) {
        for (var k = i + 1u; k < 4u; k++) {
            let share = input.weights[i] * input.weights[k];
            if share > 0.001 {
                let order = select(-1.0, 1.0, input.joints[i] < input.joints[k]);
                sum += turnBetween(joints[base + u32(input.joints[i])], joints[base + u32(input.joints[k])]) * share * order;
            }
        }
    }
    // Two bones sharing a point evenly weigh a quarter.
    return sum * 4.0;
}

fn transformVertex(input: VertexInput, instance: u32) -> VertexOutput {
    if input.rootIndex == KIT_INSTANCED {
        return kitVertex(input, instance);
    }
    if input.rootIndex == CROWD_INSTANCED {
        return crowdVertex(input, instance);
    }
    var output: VertexOutput;
    var swing = vec3<f32>(0.0);
    let root = input.rootIndex + instance;
    let model = camera.rootTransforms[root];
    var localPosition = vec4<f32>(input.position, 1.0);
    var localNormal = vec4<f32>(input.normal, 0.0);
    let athlete = dot(input.weights, vec4<f32>(1.0)) > 0.0;
    if athlete {
        // Palettes are packed: the officials' follow the players' without the fixed roots between them.
        let palette = select(root, root - OFFICIAL_FIRST + OFFICIAL_PALETTE, root >= OFFICIAL_FIRST);
        let body = athleteBodies[palette * ATHLETE_VERTICES + input.index];
        var restPos = body.position;
        let restNormal = octahedral(unpack2x16snorm(body.normal));
        let base = palette * JOINT_COUNT;

        // Real-time pose-space muscle bulge on exposed skin and sock-wrapped calves (strictly zero under tucked cloth).
        let cover = coverOf(input, root);
        let onSock = input.surface == ATHLETE_SOCKS || (input.surface == ATHLETE_TRIM && input.position.y < 0.50);
        if input.surface == ATHLETE_SKIN || onSock {
            let flex = muscleFlexion(input.position, base);
            let defScale = clamp(dressValue(dressSlot(root), 5u).w, 0.5, 1.35);
            if input.surface == ATHLETE_SKIN {
                output.bend = vec3<f32>(flex, 0.0, 0.0);
                restPos += restNormal * (0.0028 * flex * defScale * (1.0 - cover));
            } else {
                // Move both walls of the solidified sock and its top stripe outward together along the leg radial.
                let shinCenter = vec3<f32>(select(-0.103, 0.103, restPos.x >= 0.0), restPos.y, 0.018);
                let outDir = normalize(restPos - shinCenter);
                restPos += outDir * (0.0028 * flex * defScale);
            }
        }

        if input.surface == ATHLETE_SKIN {
            // Only skin sinks: the two walls of a cloth face opposite ways and would cross.
            restPos -= restNormal * (cover * TUCK_SINK);
        }

        let skinned = skinAthleteDqs(base, input.joints, input.weights, restPos, restNormal);
        localPosition = vec4<f32>(skinned.position, 1.0);
        localNormal = vec4<f32>(skinned.normal, 0.0);

        if input.surface == ATHLETE_JERSEY || input.surface == ATHLETE_SHORTS {
            output.bend = bendUnder(input, base);
        }
        if input.surface == ATHLETE_HAIR {
            swing = camera.hair[palette].xyz * input.color.z;
        }
    }
    if root == 24u && input.position.y > 2.0 {
        // The overhead annotation must not become a giant triangle when the replay lens moves close.
        let markerScale = clamp(distance(camera.position.xyz, model[3].xyz) / 48.0, 0.12, 1.5);
        localPosition.x *= markerScale;
        localPosition.y = 2.08 + (localPosition.y - 2.08) * markerScale;
    }
    let world = model * localPosition + vec4<f32>(swing, 0.0);
    output.clipPosition = camera.viewProjection * world;
    output.normal = normalize((model * localNormal).xyz);
    output.color = input.color;
    // The root picks the athlete's dress slot in the fragment stage.
    output.official = root;
    output.uv = input.uv;
    output.world = world.xyz;
    output.textured = select(0u, 1u, athlete);
    output.surface = input.surface;
    output.bind = input.position;
    output.params = input.joints;
    output.tint = input.color.rgb;
    output.run = vec2<f32>(0.0);
    if root < ROOT_COUNT && root != 23u {
        output.currClip = camera.unjitteredViewProjection * world;
        let prevWorld = camera.prevRootTransforms[root] * localPosition + vec4<f32>(swing, 0.0);
        output.prevClip = camera.prevViewProjection * prevWorld;
    } else {
        output.currClip = vec4<f32>(0.0);
        output.prevClip = vec4<f32>(0.0);
    }
    return output;
}

// How far under his clothes a point of an athlete lies: what every kit covers, and his arms if his sleeves are long.
fn coverOf(input: VertexInput, root: u32) -> f32 {
    return max(input.color.x, input.color.y * dressValue(dressSlot(root), 2u).w);
}

@vertex fn shadowVs(input: VertexInput, @builtin(instance_index) instance: u32) -> @builtin(position) vec4<f32> {
    let vertex = transformVertex(input, instance);
    return camera.lightViewProjection * vec4<f32>(vertex.world, 1.0);
}

@vertex fn shadowMovingVs(input: VertexInput, @builtin(instance_index) instance: u32) -> @builtin(position) vec4<f32> {
    return camera.movingLightViewProjection * vec4<f32>(transformVertex(input, instance).world, 1.0);
}

@vertex fn shadowSurroundVs(input: VertexInput, @builtin(instance_index) instance: u32) -> @builtin(position) vec4<f32> {
    let clip = camera.lightViewProjection * vec4<f32>(transformVertex(input, instance).world, 1.0);
    return vec4<f32>(clip.xy / SURROUND_SCALE, clip.zw);
}

@vertex fn vs(input: VertexInput, @builtin(instance_index) instance: u32) -> VertexOutput {
    var output = transformVertex(input, instance);
    let cover = coverOf(input, output.official);
    if output.textured == 1u && cover > 0.0 {
        // Skin under a shirt keeps its place on the screen and only its depth moves back along the line of sight, so
        // the cloth over it wins the pixel in every pose, however the two were skinned.
        let away = normalize(output.world - camera.position.xyz);
        output.clipPosition = camera.viewProjection * vec4<f32>(output.world + away * (cover * TUCK_DEPTH), 1.0);
    }
    return output;
}

fn materialHash(cell: vec2<i32>) -> f32 {
    var h = bitcast<u32>(cell.x) * 1597334677u ^ bitcast<u32>(cell.y) * 3812015801u;
    h = (h ^ (h >> 16u)) * 2246822519u;
    return f32(h & 0x00ffffffu) / 16777215.0;
}

fn materialNoise(p: vec2<f32>) -> f32 {
    let cell = vec2<i32>(floor(p));
    let f = fract(p);
    let blend = f * f * (3.0 - 2.0 * f);
    return mix(mix(materialHash(cell), materialHash(cell + vec2<i32>(1, 0)), blend.x),
               mix(materialHash(cell + vec2<i32>(0, 1)), materialHash(cell + vec2<i32>(1, 1)), blend.x), blend.y);
}

// Daylight LED radiance relative to the sun's 3.2: crisp lit panels without clipping white board backgrounds.
const LED_RADIANCE: f32 = 1.28;
// Screen channels, authored per screen in kit.json (BoardChannel).
const BOARD_FASCIA: f32 = 1.0;
const BOARD_SCOREBOARD: f32 = 2.0;
// The fascia's bezel in metres; kit_pieces runs the quad's v this far past the screen.
const LED_FASCIA_BEZEL: f32 = 0.025;
// Cabinets butt together; the dark joint is drawn as covered area because 6 mm of geometry shimmers.
const LED_SEAM_HALF: f32 = 0.003;
// Gaps between emitters keep some of the mask's scattered light, so a diode never needs over twice the radiance.
const LED_GAP_LIGHT: f32 = 0.35;
// Mean of the emitter pattern over one diode cell; dividing by it keeps brightness constant as the grid fades.
const LED_CELL_MEAN: f32 = 0.64;

// Fraction of the pixel footprint covered by a seam of half width `halfWidth` at signed distance `offset`.
fn seamCoverage(offset: f32, footprint: f32, halfWidth: f32) -> f32 {
    let width = max(footprint, 0.00001);
    return max(min(offset + 0.5 * width, halfWidth) - max(offset - 0.5 * width, -halfWidth), 0.0) / width;
}

// Round emitters in a dark mask, at the coordinate in diodes. `fade` is zero once a pixel spans over half a pitch,
// where the pattern would moire and only its average (one) is correct.
fn diodeMask(diodes: vec2<f32>, fade: f32) -> f32 {
    let cell = fract(diodes) - vec2<f32>(0.5);
    let emitter = mix(LED_GAP_LIGHT, 1.0, 1.0 - smoothstep(0.275, 0.475, length(cell)));
    return mix(1.0, emitter / LED_CELL_MEAN, fade);
}

// Each texel is one diode. Near the lens a pixel shows its diode's single colour; further away the mip chain
// averages the artwork, so nothing is thresholded per pixel.
fn ledScreen(input: VertexOutput, normal: vec3<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> vec3<f32> {
    let size = input.params.xy;
    let channel = input.params.w;
    let scoreboard = channel > BOARD_SCOREBOARD - 0.5;
    // The quad's u runs to the viewer's left, so the screen's own u is flipped.
    var coord = vec2<f32>(1.0 - input.uv.x, input.uv.y);
    var dx = vec2<f32>(-duvdx.x, duvdx.y);
    var dy = vec2<f32>(-duvdy.x, duvdy.y);
    var dimensions = vec2<f32>(textureDimensions(scoreboardContent));
    var diodes = coord * dimensions;
    var layer = 0;
    var lit = 1.0;
    if !scoreboard {
        let perimeterState = camera.boardPerimeter;
        let state = select(perimeterState, camera.boardFascia, channel > BOARD_FASCIA - 0.5);
        dimensions = vec2<f32>(textureDimensions(boardStrips));
        // The screen's height sets the creative's length, so a shallow fascia shows it smaller, never stretched.
        let creative = size.y * dimensions.x / dimensions.y;
        let panel = max(input.run.y, 0.001);
        let metres = input.run.x + coord.x * size.x;
        dx.x = dx.x * size.x / creative;
        dy.x = dy.x * size.x / creative;
        // Each panel's creative slides left and the next one follows it in from the panel's right.
        let at = fract(metres / panel);
        let sliding = at >= 1.0 - state.z;
        layer = i32(select(state.x, state.y, sliding) + 0.5);
        let centred = 0.5 + (fract(at + state.z) - 0.5) * panel / creative;
        diodes = vec2<f32>(centred * dimensions.x, coord.y * dimensions.y);
        // A panel longer than its creative continues that creative's plain edge.
        coord.x = clamp(centred, 0.5 / dimensions.x, 1.0 - 0.5 / dimensions.x);
        let footprint = (abs(duvdx.x) + abs(duvdy.x)) * size.x;
        let edge = min(input.uv.x, 1.0 - input.uv.x) * size.x;
        lit = 1.0 - clamp(seamCoverage(edge, footprint, LED_SEAM_HALF), 0.0, 1.0);
        // The fascia's v runs past 0..1 for its bezel, shaded by width: a rail that thin breaks into dashes.
        // Measured against the pixel's height on the screen, so a screen seen end-on keeps a sharp edge.
        let rise = max(abs(duvdx.y) + abs(duvdy.y), 0.00001);
        let inside = min(input.uv.y, 1.0 - input.uv.y);
        if channel > BOARD_FASCIA - 0.5 {
            let pixels = LED_FASCIA_BEZEL / size.y / rise;
            // How dark the band gets follows its projected width alone. Following where a pixel's row falls on it
            // breaks a band one or two pixels high into dashes.
            let strength = smoothstep(1.0, 2.5, pixels);
            // So it runs from past the quad, whose edge MSAA resolves, until it is two pixels high.
            let reach = max(2.0 - pixels, 0.0);
            let covered = clamp(reach + 0.5 - inside / rise, 0.0, 1.0);
            // Light is scaled before the tonemap, so shade that should look linear needs the display's curve.
            lit *= pow(1.0 - strength * covered, 2.2);
        }
        coord.y = clamp(coord.y, 0.5 / dimensions.y, 1.0 - 0.5 / dimensions.y);
    }
    let perPixel = (abs(dx) + abs(dy)) * dimensions;
    let fade = 1.0 - smoothstep(0.25, 0.6, max(perPixel.x, perPixel.y));
    let at = mix(coord, (floor(coord * dimensions) + vec2<f32>(0.5)) / dimensions, fade);
    var colour: vec3<f32>;
    if scoreboard {
        colour = textureSampleGrad(scoreboardContent, surfaceSampler, at, dx, dy).rgb;
    } else {
        colour = textureSampleGrad(boardStrips, surfaceSampler, at, layer, dx, dy).rgb;
    }
    // LED packages throw most light forward: panels seen along their face fall to under half brightness.
    let facing = abs(dot(normal, normalize(camera.position.xyz - input.world)));
    let angular = mix(0.45, 1.0, smoothstep(0.0, 0.5, facing));
    return colour * diodeMask(diodes, fade) * lit * angular * LED_RADIANCE;
}

// How much of a pixel `width` cells wide a row of bars covers, one bar per cell from `low` to `high`. Being the exact
// average, it fades a street's windows into its walls with distance where sampling would shimmer.
fn barCover(at: f32, width: f32, low: f32, high: f32) -> f32 {
    let a = at - 0.5 * width;
    let b = at + 0.5 * width;
    let filled = (floor(b) - floor(a)) * (high - low) + clamp(fract(b), low, high) - clamp(fract(a), low, high);
    return clamp(filled / width, 0.0, 1.0);
}

struct KitTexels {
    // What the photograph adds to its layer's own colour, already multiplied by it.
    colour: vec3<f32>,
    relief: vec3<f32>,
    ao: f32,
    roughness: f32,
    metal: f32,
}

// `uv` counts tiles upwards, as a wall does; the rows of a texture run down.
fn kitTexels(layer: i32, uv: vec2<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> KitTexels {
    let down = vec2<f32>(1.0, -1.0);
    let at = uv * down;
    let dx = duvdx * down;
    let dy = duvdy * down;
    // The last mip of all is the photograph's mean. A bond of bricks or tiles cannot be taken from elsewhere, so its
    // lighter and darker patches are evened out instead: they are what gives a repeated photograph away.
    let whole = textureSampleLevel(kitColour, surfaceSampler, vec2<f32>(0.5), layer, 16.0).rgb;
    let nearby = textureSampleLevel(kitColour, surfaceSampler, at, layer, 7.0).rgb;
    let mean = mix(nearby, whole, max(KIT_TRAITS[layer].z, 0.15));
    let colour = textureSampleGrad(kitColour, surfaceSampler, at, layer, dx, dy).rgb / max(mean, vec3<f32>(0.001));
    let relief = textureSampleGrad(kitRelief, surfaceSampler, at, layer, dx, dy);
    let surface = textureSampleGrad(kitSurface, surfaceSampler, at, layer, dx, dy);
    return KitTexels(colour * KIT_TONES[layer].rgb, relief.rgb * 2.0 - 1.0, surface.r, relief.a, surface.b);
}

fn mixTexels(a: KitTexels, b: KitTexels, share: f32) -> KitTexels {
    return KitTexels(mix(a.colour, b.colour, share), mix(a.relief, b.relief, share), mix(a.ao, b.ao, share),
        mix(a.roughness, b.roughness, share), mix(a.metal, b.metal, share));
}

// A stand is hundreds of tiles long. Concrete is floor underfoot and older in places; what has no pattern takes
// stretches from elsewhere in its photograph.
fn kitMaterial(asked: i32, uv: vec2<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>, normal: vec3<f32>, world: vec3<f32>) -> KitTexels {
    let layer = select(asked, KIT_CONCRETE_FLOOR, asked == KIT_CONCRETE && normal.y > 0.7);
    let tiles = KIT_TRAITS[asked].x / KIT_TRAITS[layer].x;
    let own = kitTexels(layer, uv * tiles, duvdx * tiles, duvdy * tiles);
    let isAgeing = layer == KIT_CONCRETE;
    if !isAgeing && KIT_TRAITS[layer].z < 0.5 {
        return own;
    }
    let place = world.xz * 0.19 + vec2<f32>(world.y * 0.31, -world.y * 0.27);
    let share = smoothstep(0.46, 0.62, 0.7 * materialNoise(place) + 0.3 * materialNoise(place * 4.3 + 11.0));
    if share <= 0.0 {
        return own;
    }
    let other = select(layer, KIT_CONCRETE_AGED, isAgeing);
    let resize = KIT_TRAITS[asked].x / KIT_TRAITS[other].x;
    return mixTexels(own, kitTexels(other, uv * resize + vec2<f32>(0.37, 0.61), duvdx * resize, duvdy * resize), share);
}

// How much dirt the rain has drawn down a wall: runs as wide as a hand and metres long, darkest in patches.
fn rainStain(metres: vec2<f32>) -> f32 {
    let runs = materialNoise(vec2<f32>(metres.x * 3.1, metres.y * 0.22));
    let fine = materialNoise(vec2<f32>(metres.x * 11.0, metres.y * 0.5) + 7.3);
    let patchy = materialNoise(metres * vec2<f32>(0.23, 0.13) + 3.9);
    return smoothstep(0.45, 0.95, runs * 0.7 + fine * 0.3) * smoothstep(0.25, 0.75, patchy);
}

struct Street {
    base: vec3<f32>,
    glow: vec3<f32>,
    relief: vec3<f32>,
    roughness: f32,
    ao: f32,
}

fn facade(uv: vec2<f32>, tint: vec3<f32>, layer: i32, params: vec4<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>, world: vec3<f32>) -> Street {
    let width = max(abs(duvdx) + abs(duvdy), vec2<f32>(0.0005));
    let bay = vec2<i32>(floor(uv));
    let shop = fract(params.w) > 0.25 && uv.y < 1.0;
    // Windows stop under the eaves or the parapet.
    let storeys = 1.0 - smoothstep(params.z - 0.5 * width.y, params.z + 0.5 * width.y, uv.y);
    let halfSize = select(WINDOW_HALF, SHOP_HALF, shop);
    let centre = vec2<f32>(0.5, select(0.54, 0.46, shop));
    let low = centre - halfSize;
    let high = centre + halfSize;
    let opening = barCover(uv.x, width.x, low.x, high.x) * barCover(uv.y, width.y, low.y, high.y) * storeys;
    let pane = barCover(uv.x, width.x, low.x + WINDOW_FRAME.x, high.x - WINDOW_FRAME.x)
        * barCover(uv.y, width.y, low.y + WINDOW_FRAME.y, high.y - WINDOW_FRAME.y) * storeys;
    // Glass sits a hand's depth inside the wall, so the lintel shades its upper edge.
    let lintel = barCover(uv.y, width.y, high.y - 0.10, high.y);
    let sill = barCover(uv.x, width.x, low.x - 0.03, high.x + 0.03) * barCover(uv.y, width.y, low.y - 0.035, low.y) * storeys;
    // Curtains and blinds make neighbours differ; a window smaller than a pixel only has the street's average.
    let own = materialHash(bay + vec2<i32>(i32(params.w) * 37, i32(params.w) * 11));
    let curtain = mix(select(0.0, 0.34 * own, own > 0.55), 0.10, smoothstep(0.3, 1.0, max(width.x, width.y)));
    let glass = vec3<f32>(0.030, 0.036, 0.042) + vec3<f32>(0.92, 0.88, 0.80) * curtain;
    let weather = materialNoise(vec2<f32>(world.x + world.z, world.y) * vec2<f32>(0.35, 0.16) + params.w)
        * 0.6 + materialNoise(vec2<f32>(world.x - world.z, world.y) * 1.7) * 0.4;
    let tiles = params.xy / KIT_TRAITS[layer].x;
    let wall = kitTexels(layer, uv * tiles, duvdx * tiles, duvdy * tiles);
    var base = wall.colour * tint * (0.84 + 0.26 * weather);
    base = mix(base, vec3<f32>(0.52, 0.51, 0.48), max(sill, opening - pane));
    base = mix(base, glass * (1.0 - 0.6 * lintel), pane);
    let foot = mix(0.72, 1.0, smoothstep(0.0, 1.6, world.y));
    let someone = mix(select(0.0, 0.45 + 0.55 * fract(own * 7.3), own < WINDOWS_LIT), 0.28, smoothstep(0.3, 1.0, max(width.x, width.y)));
    let glow = WINDOW_GLOW * pane * camera.weather.x * select(someone, 1.0, shop);
    let relief = mix(wall.relief, vec3<f32>(0.0, 0.0, 1.0), opening);
    return Street(base, glow, relief, mix(wall.roughness, 0.14, pane), mix(wall.ao, 1.0, opening) * foot * (1.0 - 0.35 * lintel * opening));
}

// Three planes of noise stand in for noise through space, so a clump keeps its shape on every side of the crown.
fn leafNoise(world: vec3<f32>, scale: f32) -> f32 {
    let p = world * scale;
    return (materialNoise(p.xy + 3.1) + materialNoise(p.yz + 17.7) + materialNoise(p.zx + 41.3)) / 3.0;
}

// The surface normal under a tangent space relief. The frame comes from the screen's own steps across the surface and its
// texture, so it follows a deformed mesh without tangents in the vertices.
fn relieved(normal: vec3<f32>, relief: vec3<f32>, dpdx: vec3<f32>, dpdy: vec3<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> vec3<f32> {
    let perpendicularX = cross(dpdy, normal);
    let perpendicularY = cross(normal, dpdx);
    let tangent = perpendicularX * duvdx.x + perpendicularY * duvdy.x;
    let bitangent = perpendicularX * duvdx.y + perpendicularY * duvdy.y;
    // Products of two pixel-sized steps: their square is around 1e-16 up close, and a floor above that silently
    // flattens every relief in the scene. This one only guards against zero.
    let scale = inverseSqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 1e-30));
    return normalize(tangent * scale * relief.x + bitangent * scale * relief.y + normal * relief.z);
}

// The normal of a surface raised by a height that changes by `rise` metres over one pixel across and one down.
fn creased(normal: vec3<f32>, rise: vec2<f32>, dpdx: vec3<f32>, dpdy: vec3<f32>) -> vec3<f32> {
    let perpendicularX = cross(dpdy, normal);
    let perpendicularY = cross(normal, dpdx);
    let area = dot(dpdx, perpendicularX);
    return normalize(max(abs(area), 1e-20) * normal - sign(area) * (rise.x * perpendicularX + rise.y * perpendicularY));
}

struct KitShading {
    colour: vec3<f32>,
    alpha: f32,
}

// Club colours on seats and steel are pigment left outdoors: ultraviolet greys them long before they are replaced.
const FADE_MUTE: f32 = 0.24;
const FADE_CHALK: f32 = 0.025;

fn sunFaded(colour: vec3<f32>) -> vec3<f32> {
    return mix(colour, vec3<f32>(dot(colour, LUMINANCE)), FADE_MUTE) * (1.0 - 2.0 * FADE_CHALK) + vec3<f32>(FADE_CHALK);
}

fn shadeKit(input: VertexOutput, geometricNormal: vec3<f32>, dpdxWorld: vec3<f32>, dpdyWorld: vec3<f32>, duvdx: vec2<f32>, duvdy: vec2<f32>) -> KitShading {
    // Sheets, nets and flags are seen from both sides; lighting the back face with the front normal turns roof
    // undersides into glowing ceilings.
    let toEye = camera.position.xyz - input.world;
    let normal = select(geometricNormal, -geometricNormal, dot(geometricNormal, toEye) < 0.0);
    let tint = select(input.color.rgb, input.tint, input.params.z > 0.5);
    var base = tint;
    var shadingNormal = normal;
    var roughness = 0.85;
    var metallic = 0.0;
    var ao = 1.0;
    var alpha = input.color.a;
    var emitted = vec3<f32>(0.0);
    // Outside the ground no stand throws its colour back.
    var bowl = IN_BOWL;
    if input.surface >= KIT_TEXTURED {
        let layer = i32(input.surface - KIT_TEXTURED);
        let traits = KIT_TRAITS[layer];
        let texels = kitMaterial(layer, input.uv, duvdx, duvdy, normal, input.world);
        // Mips of a square rib wave still beat against the pixel grid; regular relief has to be flat by the
        // time a rib is five pixels wide.
        let ribsPerPixel = (abs(duvdx.x) + abs(duvdy.x)) * traits.y;
        let relief = mix(texels.relief, vec3<f32>(0.0, 0.0, 1.0), smoothstep(RIB_FADE_START, RIB_FADE_END, ribsPerPixel));
        shadingNormal = relieved(normal, relief, dpdxWorld, dpdyWorld, duvdx, duvdy);
        if input.params.w > 0.5 {
            // The net texture is a coverage mask in red; mips average it, so distant mesh fades instead of aliasing.
            let eyeDistNet = length(toEye);
            // Beyond ~24 m soften net alpha contrast into a translucent broadcast haze (ART_DIRECTION: reads as a mass > 20 m).
            let broadcastSoft = mix(1.0, 0.54, smoothstep(22.0, 56.0, eyeDistNet));
            alpha = textureSampleGrad(kitColour, surfaceSampler, input.uv * vec2<f32>(1.0, -1.0), layer, duvdx, duvdy).r * broadcastSoft;
            // Emphasize close-up 3-ply twisted braid & 14.5 mm knot-dome relief so strands never read as flat white lines.
            let closeNet = 1.0 - smoothstep(4.5, 14.0, eyeDistNet);
            let braidDetail = normalize(vec3<f32>(relief.xy * mix(1.0, 1.85, closeNet), max(relief.z, 0.15)));
            shadingNormal = relieved(normal, braidDetail, dpdxWorld, dpdyWorld, duvdx, duvdy);
            let knotAo = mix(texels.ao, pow(clamp(texels.ao, 0.05, 1.0), 1.85), closeNet);
            base = tint * mix(0.92, 0.72 + 0.28 * knotAo, closeNet);
            // Strong cylindrical strand modeling up close (low sun-flattening), blending to bright haze at broadcast range.
            shadingNormal = normalize(shadingNormal + camera.sunAndEnvironment.xyz * mix(NET_CORD_ROUND, 0.18, closeNet));
            let viewDirNet = normalize(toEye);
            let netRim = pow(1.0 - max(dot(shadingNormal, viewDirNet), 0.0), 2.2);
            let netSun = sunlightVisibility(input.world, normal);
            emitted += base * netRim * (camera.sunRadiance.rgb * netSun * 0.18 + environmentLight(shadingNormal, 4) * camera.sunAndEnvironment.w * 0.18) * broadcastSoft;
        } else {
            base = texels.colour * select(tint, sunFaded(tint), input.params.z > 0.5);
        }
        ao = texels.ao;
        roughness = clamp(texels.roughness, 0.05, 1.0);
        metallic = texels.metal;
        if input.params.w <= 0.5 {
            // World-space macro and meso weathering breaks up repeated concrete, steel and seat tiles across a stand.
            let macroWear = materialNoise(input.world.xz * 0.13 + vec2<f32>(input.world.y * 0.17, -input.world.y * 0.11));
            let mesoWear = materialNoise(input.world.xz * 0.62 + vec2<f32>(-input.world.y * 0.45, input.world.y * 0.38));
            let weather = macroWear * 0.65 + mesoWear * 0.35;
            // Powder-coated steel stays clean; concrete and brick carry the seasons.
            let wear = KIT_TONES[layer].w;
            base *= 0.985 - 0.5 * wear + wear * weather;
            roughness = clamp(roughness + (0.5 - weather) * (0.04 + 0.66 * wear), 0.08, 0.98);
            if traits.w > 0.5 && abs(normal.y) < 0.5 {
                let stain = rainStain(input.uv * traits.x);
                base *= 1.0 - 0.30 * stain;
                roughness = clamp(roughness + 0.08 * stain, 0.08, 0.98);
            }
            // Splashes and dust darken walls where they meet the ground.
            let isClean = wear < 0.1;
            ao *= mix(select(0.86, 0.94, isClean), 1.0, smoothstep(0.0, select(1.1, 0.45, isClean), input.world.y));
        }
    } else if input.surface == CROWD_SURFACE {
        // Tactile spectator clothing micro-variation, subtle drape fold modeling, and soft warm skin scatter so
        // close-up front-row fans read naturally without flat plastic/clay surfaces.
        let clothMacro = materialNoise(input.world.xz * 3.8 + vec2<f32>(input.world.y * 5.2, 2.7)) - 0.5;
        let clothFine = materialNoise(input.world.xz * 24.0 + vec2<f32>(input.world.y * 28.0, 6.1)) - 0.5;
        let crowdFoot = max(length(dpdxWorld), length(dpdyWorld));
        let fineVis = 1.0 - smoothstep(0.004, 0.018, crowdFoot);
        let isSkin = input.params.x < 0.60;
        let foldMod = select(1.0 + clothMacro * 0.14 + clothFine * 0.08 * fineVis, 1.0 + clothMacro * 0.04, isSkin);
        base = input.color.rgb * foldMod;
        roughness = select(
            clamp(max(input.params.x, 0.80) + clothMacro * 0.10 - clothFine * 0.05 * fineVis, 0.72, 0.96),
            clamp(input.params.x + clothFine * 0.05 * fineVis, 0.46, 0.64),
            isSkin
        );
        // Subtle crevice darkening under arms/chins/knees via upward normal hem AO + vertical seat shadow gradient.
        let upwardAo = mix(0.80, 1.02, clamp(normal.y * 0.5 + 0.5, 0.0, 1.0));
        ao = clamp(input.params.y * upwardAo, 0.25, 1.0);
        let viewDirC = normalize(toEye);
        let nvCrowd = max(dot(normal, viewDirC), 0.0);
        if isSkin {
            // Subtle warm wrap-diffuse skin subsurface scatter lifts shadowed jaw/cheek planes off flat clay grey.
            let sunC = camera.sunAndEnvironment.xyz;
            let wrap = clamp((dot(normal, sunC) + 0.45) / 1.45, 0.0, 1.0);
            let sss = pow(1.0 - nvCrowd, 2.2) * 0.14 + wrap * 0.08;
            emitted += base * vec3<f32>(1.18, 0.86, 0.72) * sss * (environmentLight(normal, 4) * camera.sunAndEnvironment.w * 0.85);
        } else {
            // Soft cotton/jersey grazing rim sheen separates garments cleanly against dark seats.
            let crowdSheen = pow(1.0 - nvCrowd, 3.2) * 0.12 * fineVis;
            emitted += base * crowdSheen * (environmentLight(normal, 4) * camera.sunAndEnvironment.w * 0.85);
        }
    } else if input.surface == 32u {
        // Route both flag_cloth (params.w > 1.5) and club-tinted flag_sleeve (params.w > 0.5 && params.z > 0.5)
        // through the knitted trilobal polyester cloth shader so sleeve and fly read as one continuous sewn fabric.
        let isFlagPanel = input.params.w > 1.5;
        let isFlagSleeve = input.params.w > 0.5 && input.params.w <= 1.5 && input.params.z > 0.5;
        if isFlagPanel || isFlagSleeve {
            let footprintUv = max(length(duvdx), length(duvdy));
            // TAA-safe organic woven polyester micro-texture (zero Nyquist scanline banding or waffle grid).
            let fineFade = 1.0 - smoothstep(0.008, 0.026, footprintUv);
            let stitchFade = 1.0 - smoothstep(0.010, 0.030, footprintUv);
            let grainA = materialNoise(input.uv * vec2<f32>(26.0, 20.0)) - 0.5;
            let grainB = materialNoise(input.uv * vec2<f32>(58.0, 44.0) + vec2<f32>(3.1, 7.4)) - 0.5;
            let fabricMicro = (grainA * 0.55 + grainB * 0.45) * fineFade;
            var hem = 0.0;
            var stitch = 0.0;
            var hoistGather = 0.0;
            var catenaryFold = 0.0;
            if isFlagPanel {
                // Crisp double-ply folded perimeter hem (~1.6 cm) + legible twin-needle top-stitch + hoist sleeve gathers.
                let edgeTop = 1.0 - smoothstep(0.032, 0.048, 1.0 - input.uv.y);
                let edgeBot = 1.0 - smoothstep(0.032, 0.048, input.uv.y);
                let edgeFly = 1.0 - smoothstep(0.026, 0.042, 1.0 - input.uv.x);
                hem = max(max(edgeTop, edgeBot), edgeFly);
                let sleeveSeam = exp(-pow((input.uv.x - 0.038) / 0.009, 2.0));
                let gatherEnv = 1.0 - smoothstep(0.0, 0.26, input.uv.x);
                hoistGather = gatherEnv * (0.5 + 0.5 * sin(input.uv.y * 32.0 + 1.1 * sin(input.uv.x * 16.0)));
                // Diagonal catenary tension ripples radiating from top-hoist corner (0,1) toward bottom-fly (1,0).
                let diagCoord = input.uv.x * 5.2 - (1.0 - input.uv.y) * 4.4;
                let diagEnv = smoothstep(0.0, 0.18, input.uv.x) * (1.0 - 0.4 * input.uv.y);
                catenaryFold = sin(diagCoord * 3.14159265 + camera.position.w * 2.2) * diagEnv;
                let stitchLine = (exp(-pow((1.0 - input.uv.y - 0.040) / 0.0052, 2.0))
                    + exp(-pow((input.uv.y - 0.040) / 0.0052, 2.0))
                    + exp(-pow((1.0 - input.uv.x - 0.034) / 0.0046, 2.0))) * stitchFade;
                let stitchDash = 0.35 + 0.65 * sin((input.uv.x + input.uv.y) * 185.0);
                stitch = clamp(stitchLine * stitchDash + sleeveSeam * 0.90, 0.0, 1.0);
            } else {
                // Sewn sleeve wrap along the post: double-ply tension puckering bridging cleanly into the fly.
                hem = 0.40;
                hoistGather = 0.5 + 0.5 * sin(input.uv.y * 30.0);
            }
            // Crisp tangent-space hem step ridge, stitch groove, hoist-gathering creases, and diagonal tension relief.
            let hemRidge = (hem * (1.0 - hem) * 4.0) * 0.42;
            let reliefX = fabricMicro * 0.14 - (stitch * 0.26) + hemRidge + catenaryFold * 0.12;
            let reliefY = fabricMicro * 0.14 - (stitch * 0.22) + hoistGather * 0.30 - catenaryFold * 0.10;
            shadingNormal = relieved(normal, normalize(vec3<f32>(reliefX, reliefY, 1.0)), dpdxWorld, dpdyWorld, duvdx, duvdy);
            // Rich directional fold modeling and crevice AO so folds read clearly in both sun and stand shadow.
            let viewDir = normalize(toEye);
            let waveCrest = clamp(dot(normal, normalize(vec3<f32>(0.34, 0.70, 0.62))), -1.0, 1.0);
            let foldAO = select(0.90 + 0.10 * hoistGather, clamp(0.70 + 0.40 * waveCrest + 0.08 * catenaryFold, 0.52, 1.18), isFlagPanel);
            let clothNoise = materialNoise(input.uv * vec2<f32>(10.0, 8.0));
            base = base
                * (0.94 + 0.10 * clothNoise + 0.045 * fabricMicro)
                * (1.0 - 0.14 * hem)
                * (1.0 - 0.18 * stitch)
                * (1.0 - 0.08 * hoistGather);
            ao *= clamp(foldAO, 0.52, 1.06) * mix(1.0, 0.85, hem);
            roughness = clamp(0.58 + 0.10 * (clothNoise - 0.5) + 0.10 * hem - 0.06 * fabricMicro, 0.44, 0.82);
            metallic = 0.0;
            // Strong warm backlit single-ply sunlight transmission (contrasting vividly with opaque double-ply hem)
            // + crisp grazing trilobal polyester sheen along fold crests.
            let sunDir = camera.sunAndEnvironment.xyz;
            let sunVis = sunlightVisibility(input.world, normal);
            let plyTrans = mix(1.0, 0.35, hem);
            let backScatter = pow(clamp(dot(-viewDir, sunDir), 0.0, 1.0), 1.8) * 0.72 + 0.34 * max(-dot(shadingNormal, sunDir), 0.0) + 0.18 * max(dot(shadingNormal, sunDir), 0.0);
            emitted += base * camera.sunRadiance.rgb * sunVis * backScatter * plyTrans * 0.54;
            let nvFlag = max(dot(shadingNormal, viewDir), 0.0);
            let clothSheen = pow(1.0 - nvFlag, 2.4) * 0.30 * clamp(foldAO, 0.56, 1.15);
            let skyGlow = environmentLight(shadingNormal, 4) * camera.sunAndEnvironment.w;
            emitted += mix(base * 1.40, vec3<f32>(1.0, 0.98, 0.88), 0.36) * clothSheen * (camera.sunRadiance.rgb * sunVis * 0.42 + skyGlow * 0.95);
        } else {
            let macroWear = materialNoise(input.world.xz * 0.15 + vec2<f32>(input.world.y * 0.19, 4.3));
            let mesoWear = materialNoise(input.world.xz * 0.72 - vec2<f32>(input.world.y * 0.51, 9.1));
            let weather = macroWear * 0.65 + mesoWear * 0.35;
            base *= 0.90 + 0.16 * weather;
            roughness = clamp(input.params.x + (0.5 - weather) * 0.16, 0.12, 0.98);
            metallic = input.params.y;
            // Corner flag hardware finish: satin PVC sheen on white post, molded EPDM satin dome cap, matte rubber socket.
            if input.params.w > 0.5 && input.params.z < 0.5 {
                let isWhitePost = base.r > 0.50;
                if isWhitePost {
                    roughness = clamp(0.24 + (0.5 - weather) * 0.06, 0.18, 0.34);
                } else if input.world.y > 0.8 {
                    // Molded EPDM top safety cap catches a crisp sky dome highlight so it reads cleanly against stands.
                    base = max(base, vec3<f32>(0.055, 0.058, 0.062));
                    roughness = 0.42;
                } else {
                    let rubGrain = materialNoise(input.world.xz * 95.0 + vec2<f32>(input.world.y * 95.0, 1.7)) - 0.5;
                    roughness = clamp(0.76 + rubGrain * 0.14, 0.66, 0.90);
                    ao *= mix(0.72, 1.0, smoothstep(0.0, 0.018, input.world.y));
                }
            }
            // Translucent dugout polycarbonate & glass: crisp mip-0 Fresnel sky/stadium reflection + sun highlight
            // divided by alpha (since straight-alpha blending multiplies srcColor by alpha) so clear glazing visibly
            // reflects the sky dome and curves even inside stadium shade.
            if alpha < 0.92 {
                let viewDir = normalize(toEye);
                let nvGlass = max(dot(normal, viewDir), 0.0);
                let fresnel = 0.14 + 0.86 * pow(1.0 - nvGlass, 2.8);
                let refl = reflect(-viewDir, normal);
                let skyRefl = environmentLight(refl, 0) * camera.sunAndEnvironment.w;
                let sunHalf = normalize(camera.sunAndEnvironment.xyz + viewDir);
                let sunSpec = pow(max(dot(normal, sunHalf), 0.0), 48.0) * camera.sunRadiance.rgb * sunlightVisibility(input.world, normal) * 1.10;
                roughness = 0.06;
                let outAlpha = clamp(alpha + fresnel * 0.42, 0.22, 0.92);
                emitted += fresnel * (skyRefl * 1.65 + sunSpec) / max(outAlpha, 0.28);
                alpha = outAlpha;
            } else if input.params.w < 0.5 && input.params.x < 0.36 && input.params.y < 0.1 && base.b > base.r && base.r < 0.09 {
                // Stadium hospitality boxes & exterior curtain glazing (curtain_glass): crisp metallic intermediate
                // mullions, architectural mip-0 Fresnel reflection (sky above, pitch green below), and subtle recessed
                // warm hospitality suite depth so glazed boxes never read as flat opaque blue panels.
                let viewDir = normalize(toEye);
                let nvWin = max(dot(normal, viewDir), 0.0);
                let glassFresnel = 0.08 + 0.92 * pow(1.0 - nvWin, 3.4);
                let reflWin = reflect(-viewDir, normal);
                let skyReflWin = environmentLight(reflWin, 0) * camera.sunAndEnvironment.w;
                let bowlRefl = mix(vec3<f32>(0.045, 0.075, 0.032) * camera.sunAndEnvironment.w, skyReflWin, smoothstep(-0.10, 0.22, reflWin.y));
                let isShadedBox = input.params.x > 0.20;
                // Secondary slim aluminum mullion grid (1.45 m x 2.1 m) inside structural bays
                let panCoordX = (input.world.x + input.world.z) / 1.45;
                let panCoordY = input.world.y / 2.10;
                let panX = fract(panCoordX);
                let panY = fract(panCoordY);
                let mullion = step(0.968, panX) + step(panX, 0.032) + step(0.974, panY);
                if mullion > 0.5 {
                    base = vec3<f32>(0.055, 0.060, 0.068);
                    roughness = 0.32;
                    metallic = 0.85;
                } else {
                    // Subtle parallax-recessed interior suite lighting + glass pane reflection variation
                    let cellId = floor(vec2<f32>(panCoordX, panCoordY));
                    let paneVar = materialNoise(cellId * 1.73);
                    let warmSuite = smoothstep(0.50, 0.88, panY) * (0.24 + 0.58 * paneVar) * (1.0 - glassFresnel * 0.55);
                    let downlight = smoothstep(0.86, 0.95, panY) * (0.5 + 0.5 * sin(panX * 6.2831853)) * (0.35 + 0.65 * paneVar);
                    let interiorGain = select(0.45 + 1.10 * camera.weather.x, 0.65 + 1.35 * camera.weather.x, isShadedBox);
                    let interior = vec3<f32>(0.36, 0.29, 0.20) * (warmSuite * 0.45 + downlight * 0.55) * interiorGain;
                    // Subtle per-pane glass tilt variation breaks up monolithic reflections across adjacent boxes
                    let tiltN = normalize(normal + vec3<f32>((paneVar - 0.5) * 0.04, 0.0, (0.5 - paneVar) * 0.04));
                    shadingNormal = tiltN;
                    base = vec3<f32>(0.018, 0.025, 0.032);
                    roughness = select(0.05, 0.10, isShadedBox);
                    metallic = 0.0;
                    let reflScale = select(1.10, 0.72, isShadedBox);
                    emitted += glassFresnel * bowlRefl * reflScale + interior;
                }
            }
        }
    } else if input.surface == FACADE {
        let street = facade(input.uv, input.color.rgb, i32(input.color.a + 0.5), input.params, duvdx, duvdy, input.world);
        shadingNormal = relieved(normal, street.relief, dpdxWorld, dpdyWorld, duvdx, duvdy);
        alpha = 1.0;
        base = street.base;
        roughness = street.roughness;
        ao = street.ao;
        emitted = street.glow;
        bowl = OPEN_AIR;
    } else if input.surface == FOLIAGE {
        let footprint = length(dpdxWorld) + length(dpdyWorld);
        let clump = mix(leafNoise(input.world, LEAF_CLUMP), 0.5, smoothstep(0.25, 0.9, footprint));
        let fine = mix(leafNoise(input.world, LEAF_FINE), 0.5, smoothstep(0.08, 0.3, footprint));
        let depth = 0.6 * clump + 0.4 * fine;
        base = input.color.rgb * (0.45 + 1.1 * depth);
        // Gaps between clumps see little sky, and the underside of a crown sees less.
        ao = clamp((0.35 + 1.3 * (depth - 0.2)) * mix(0.55, 1.0, smoothstep(-0.7, 0.5, geometricNormal.y)), 0.15, 1.0);
        shadingNormal = normalize(geometricNormal + 1.5 * (vec3<f32>(
            leafNoise(input.world + vec3<f32>(9.0, 0.0, 0.0), LEAF_CLUMP),
            leafNoise(input.world + vec3<f32>(0.0, 9.0, 0.0), LEAF_CLUMP),
            leafNoise(input.world + vec3<f32>(0.0, 0.0, 9.0), LEAF_CLUMP)) - 0.5));
        roughness = 0.88;
        bowl = OPEN_AIR;
    } else if input.surface == KIT_LAMP {
        roughness = input.params.x;
        // Daytime sports floodlight lenses (bright baseColor) read as faceted metallic silver-glass reflector arrays
        // catching sky specular glint rather than dead dark boxes; dark concourse corridor openings stay recessed.
        if input.color.r > 0.30 {
            let opticCell = abs(sin(input.uv.x * 18.849556) * sin(input.uv.y * 12.566371));
            let viewDirL = normalize(toEye);
            let nvL = max(dot(normal, viewDirL), 0.0);
            let reflL = reflect(-viewDirL, normal);
            let skyGlint = environmentLight(reflL, 0) * camera.sunAndEnvironment.w;
            let glassF = 0.22 + 0.78 * pow(1.0 - nvL, 2.5);
            base = mix(vec3<f32>(0.42, 0.46, 0.50), vec3<f32>(0.74, 0.78, 0.82), opticCell);
            roughness = mix(0.18, 0.06, opticCell);
            metallic = 0.78;
            let dayReflector = (skyGlint * glassF * (0.45 + 0.55 * opticCell) + vec3<f32>(0.18, 0.20, 0.22) * opticCell * camera.sunAndEnvironment.w) * (1.0 - camera.weather.x);
            emitted = dayReflector + LAMP_GLOW * input.color.rgb * camera.weather.x;
        } else {
            emitted = LAMP_GLOW * input.color.rgb * camera.weather.x;
        }
    } else {
        roughness = input.params.z;
        emitted = ledScreen(input, normal, duvdx, duvdy);
    }
    let lit = shadeMaterial(base, shadingNormal, input.world, roughness, metallic, ao, sunlightVisibility(input.world, normal), bowl) + emitted;
    return KitShading(lit, alpha);
}

// The atlas holds neutral shade and masks (paint_atlas.py); every colour comes from the dress buffer, written per
// scene root from the player's look and his club's kit (AthleteDress.fs). Header vectors first, then one slot per root.
fn dressHeader(index: u32) -> vec4<f32> {
    return athleteDress[index];
}

fn dressSlot(root: u32) -> u32 {
    return DRESS_HEADER + root * DRESS_SLOT;
}

fn dressValue(slot: u32, index: u32) -> vec4<f32> {
    return athleteDress[slot + index];
}

fn coverEdge(distance: f32, footprint: f32) -> f32 {
    return clamp(0.5 - distance / max(footprint, 0.00001), 0.0, 1.0);
}

// The shirt's pattern in body space, antialiased over the pixel footprint in metres.
fn shirtColour(slot: u32, bind: vec3<f32>, footprint: f32) -> vec3<f32> {
    let primary = dressValue(slot, 0u).rgb;
    let secondary = dressValue(slot, 1u).rgb;
    let pattern = u32(dressValue(slot, 0u).w + 0.5);
    let shirt = dressHeader(4u);
    let bands = dressHeader(5u);
    let torso = 1.0 - coverEdge(shirt.w - abs(bind.x), footprint);
    var second = 0.0;
    if pattern == 1u {
        // Sash: from the wearer's left shoulder down to the right hip, front and back.
        let across = abs(bind.x - (bind.y - bands.x)) * 0.70710678;
        second = coverEdge(across - shirt.z, footprint) * torso;
    } else if pattern == 2u {
        let phase = fract(bind.x / shirt.x + 0.25);
        second = coverEdge(abs(phase - 0.5) * shirt.x - shirt.x * 0.25, footprint) * torso;
    } else if pattern == 3u {
        let phase = fract(bind.y / shirt.y + 0.25);
        second = coverEdge(abs(phase - 0.5) * shirt.y - shirt.y * 0.25, footprint);
    } else if pattern == 4u {
        second = coverEdge(abs(bind.y - bands.x) - bands.y, footprint) * torso;
    } else if pattern == 5u {
        second = coverEdge(-bind.x, footprint);
    }
    return mix(primary, secondary, second);
}

// Shirt number glyph coverage and outline at this point, sampled from the numeral cells with analytic gradients.
fn shirtNumber(slot: u32, bind: vec3<f32>, dBindDx: vec3<f32>, dBindDy: vec3<f32>) -> vec2<f32> {
    let back = dressHeader(2u);
    let front = dressHeader(3u);
    if bind.z < back.w {
        // Seen from behind, the viewer's right is the wearer's right (-X); from the front it is +X.
        return numberAt(slot, vec4<f32>(0.0, back.xyz), -1.0, bind, dBindDx, dBindDy);
    }
    return numberAt(slot, front, 1.0, bind, dBindDx, dBindDy);
}

// `place` is the number's centre, height and half width.
fn numberAt(slot: u32, place: vec4<f32>, facing: f32, bind: vec3<f32>, dBindDx: vec3<f32>, dBindDy: vec3<f32>) -> vec2<f32> {
    let number = u32(dressValue(slot, 1u).w + 0.5);
    let centre = place.xy;
    let height = place.z;
    if number == 0u || abs(bind.x - centre.x) > place.w {
        return vec2<f32>(0.0);
    }
    let cell = dressHeader(0u);
    let grid = dressHeader(1u);
    let cellHeight = height / grid.z;
    let cellWidth = cellHeight * cell.z / cell.w;
    let advance = cellWidth * grid.y * grid.w;
    let digits = select(1u, 2u, number >= 10u);
    let across = (bind.x - centre.x) * facing;
    let up = bind.y - centre.y;
    let gradX = vec2<f32>(dBindDx.x * facing / cellWidth * cell.z, -dBindDx.y / cellHeight * cell.w);
    let gradY = vec2<f32>(dBindDy.x * facing / cellWidth * cell.z, -dBindDy.y / cellHeight * cell.w);
    var result = vec2<f32>(0.0);
    for (var k = 0u; k < digits; k++) {
        let digit = select(number % 10u, number / 10u, digits == 2u && k == 0u);
        let offset = (f32(k) - 0.5 * f32(digits - 1u)) * advance;
        let local = vec2<f32>(0.5 + (across - offset) / cellWidth, 0.5 - up / cellHeight);
        if all(local > vec2<f32>(0.0)) && all(local < vec2<f32>(1.0)) {
            let columns = u32(grid.x);
            let origin = cell.xy + vec2<f32>(f32(digit % columns), f32(digit / columns)) * cell.zw;
            let glyph = textureSampleGrad(athleteAlbedo, athleteSampler, origin + local * cell.zw, gradX, gradY);
            result = max(result, vec2<f32>(glyph.a, glyph.g));
        }
    }
    return result;
}

// The club's crest: a bordered shield with one of four charges, picked by the club's own colours so that every shirt of a
// club carries the same one. Returns its colour and how much of the pixel it covers.
fn clubCrest(slot: u32, bind: vec3<f32>, footprint: f32) -> vec4<f32> {
    let place = dressHeader(DRESS_CREST);
    let at = (bind.xy - place.xy) / place.zw;
    if bind.z < dressHeader(2u).w || abs(at.x) > 1.2 || abs(at.y) > 1.2 {
        return vec4<f32>(0.0);
    }
    let primary = dressValue(slot, 0u).rgb;
    let secondary = dressValue(slot, 1u).rgb;
    let trim = dressValue(slot, 2u).rgb;
    let taper = 1.0 - pow(max(-at.y - 0.1, 0.0), 2.2);
    // The shield's top edge dips a little to its corners.
    let outside = max((abs(at.x) - taper) * place.z, (at.y - 1.0 + 0.10 * at.x * at.x) * place.w);
    let cover = coverEdge(outside, footprint);
    let field = primary * 0.45;
    let dark = dot(field, LUMINANCE);
    let charge = select(trim, secondary, abs(dot(secondary, LUMINANCE) - dark) > 0.08);
    let kind = u32(dot(primary * 97.0 + secondary * 41.0, vec3<f32>(3.0, 5.0, 7.0))) % 4u;
    var mark = 0.0;
    if kind == 0u {
        mark = coverEdge((abs(at.x - at.y * 0.6) - 0.24) * place.z, footprint);
    } else if kind == 1u {
        mark = coverEdge((abs(fract(at.x * 1.5 + 0.25) - 0.5) - 0.25) / 1.5 * place.z, footprint);
    } else if kind == 2u {
        mark = coverEdge((abs(at.y - 0.15 + 0.5 * abs(at.x)) - 0.17) * place.w, footprint);
    } else {
        mark = coverEdge((min(abs(at.x), abs(at.y - 0.15)) - 0.13) * place.z, footprint);
    }
    // A ball at the heart of the shield, ringed so it reads over any charge.
    let ball = length((at - vec2<f32>(0.0, 0.12)) * place.zw);
    mark = mix(mark, 0.0, coverEdge(ball - 0.0125, footprint));
    mark = mix(mark, 1.0, coverEdge(ball - 0.0095, footprint));
    let inside = coverEdge(outside + 0.0028, footprint);
    // Satin stitch: the thread catches the light in rows under a millimetre wide.
    let thread = 1.0 - 0.10 * (0.5 + 0.5 * sin((bind.x + bind.y) * 7800.0)) * (1.0 - smoothstep(0.0002, 0.0006, footprint));
    return vec4<f32>(mix(trim, mix(field, charge, mark), inside) * thread, cover);
}

// What dye on polyester can reach. Kit colours arrive as screen colours, and a channel at zero or a pure hue exists on
// no cloth: every thread scatters a little white. The shift keeps rival kits clearly apart, and the white is tiny
// because a blue sky would turn a greyed black navy.
const DYE_WHITE: f32 = 0.006;
const DYE_MUTE: f32 = 0.10;

fn dyed(colour: vec3<f32>) -> vec3<f32> {
    return mix(colour, vec3<f32>(dot(colour, LUMINANCE)), DYE_MUTE) * (1.0 - 2.0 * DYE_WHITE) + vec3<f32>(DYE_WHITE);
}

// Dress one player texel: masks to colours from his slot. Alpha is hair coverage; everything else is opaque.
fn dressAthlete(texel: vec4<f32>, material: u32, root: u32, bind: vec3<f32>, dBindDx: vec3<f32>, dBindDy: vec3<f32>) -> vec4<f32> {
    let slot = dressSlot(root);
    let shade = texel.r * 2.0;
    let skinTone = dressValue(slot, 5u).rgb;
    let hairColour = dressValue(slot, 6u).rgb;
    let trim = dressValue(slot, 2u).rgb;
    if material == ATHLETE_JERSEY {
        let footprint = max(length(dBindDx), length(dBindDy));
        // Long sleeves run on from the short ones in one cloth, so the short cuff's trim is the shirt's own there.
        let runsOn = dressValue(slot, 2u).w > 0.5 && abs(bind.x) > dressHeader(4u).w && bind.y > dressHeader(7u).w;
        var colour = mix(shirtColour(slot, bind, footprint), trim, select(texel.g, 0.0, runsOn));
        let crest = clubCrest(slot, bind, footprint);
        colour = mix(colour, crest.rgb, crest.a);
        let number = shirtNumber(slot, bind, dBindDx, dBindDy);
        colour = mix(mix(colour, dressValue(slot, 10u).rgb, number.y), dressValue(slot, 9u).rgb, number.x);
        return vec4<f32>(dyed(colour) * shade, 1.0);
    }
    if material == ATHLETE_SHORTS {
        let shorts = dressValue(slot, 3u).rgb;
        var colour = mix(shorts, trim, texel.g);
        if bind.z > dressHeader(2u).w {
            // Printed in whichever of the kit's colours stands out from these shorts.
            let number = numberAt(slot, dressHeader(DRESS_SHORTS_NUMBER), 1.0, bind, dBindDx, dBindDy);
            let shirt = dressValue(slot, 0u).rgb;
            let apart = abs(dot(shirt - shorts, LUMINANCE)) > abs(dot(trim - shorts, LUMINANCE));
            colour = mix(colour, select(trim, shirt, apart), number.x);
        }
        return vec4<f32>(dyed(colour) * shade, 1.0);
    }
    if material == ATHLETE_SOCKS {
        return vec4<f32>(dyed(mix(dressValue(slot, 4u).rgb, trim, texel.g)) * shade, 1.0);
    }
    if material == ATHLETE_TRIM {
        return vec4<f32>(mix(trim, dressValue(slot, 8u).rgb, texel.b) * shade, 1.0);
    }
    if material == ATHLETE_SKIN {
        let header = dressHeader(5u);
        let hair = dressValue(slot, 6u);
        let who = Complexion(skinTone, hair.rgb, dressHeader(6u).rgb, hair.w, header.z, dressValue(slot, 7u).w,
            dressHeader(DRESS_HAIR).z, header.w);
        return vec4<f32>(skinColour(texel, who), 1.0);
    }
    if material == ATHLETE_HAIR {
        return vec4<f32>(hairOnSkin(texel, skinTone, hairColour), texel.a);
    }
    if material == ATHLETE_EYES {
        return vec4<f32>(eyeColour(texel, skinTone, hairColour), 1.0);
    }
    if material == ATHLETE_BOOTS {
        let colour = mix(dressValue(slot, 7u).rgb, dressValue(slot, 8u).rgb, texel.g) * shade;
        return vec4<f32>(mix(colour, vec3<f32>(shade), texel.b), 1.0);
    }
    return vec4<f32>(texel.rgb, 1.0);
}

// A spectator from the same atlas: a club shirt or a casual top, trousers, sneakers, and the skin and hair
// of the country's own people. The seat hash never touches the sporting stream.
fn crowdDress(texel: vec4<f32>, material: u32, seatId: u32, clubPrimary: vec3<f32>, who: vec2<f32>) -> vec4<f32> {
    let colour = crowdColour(texel, material, seatId, clubPrimary, who);
    // Nobody in the stands is close enough for the edge of his hair to need cutting out.
    return vec4<f32>(colour, 1.0);
}

fn crowdColour(texel: vec4<f32>, material: u32, seatId: u32, clubPrimary: vec3<f32>, who: vec2<f32>) -> vec3<f32> {
    let h3 = crowdHash(seatId, 4u);
    let h4 = crowdHash(seatId, 5u);
    let h5 = crowdHash(seatId, 6u);
    let shade = texel.r * 2.0;
    if material == ATHLETE_JERSEY || material == ATHLETE_TRIM {
        if h4 < 0.46 {
            let clubLum = dot(clubPrimary, vec3<f32>(0.2126, 0.7152, 0.0722));
            let shirt = mix(clubPrimary, vec3<f32>(clubLum), mix(0.04, 0.34, h3)) * mix(0.62, 1.05, h5);
            // Without the kit's trim: its thin lines do not survive a shirt of a hundred triangles.
            return dyed(shirt) * shade;
        }
        if h4 < 0.64 {
            return vec3<f32>(0.76, 0.76, 0.74) * mix(0.86, 1.04, h5) * shade;
        }
        var jackets = array<vec3<f32>, 6>(
            vec3<f32>(0.035, 0.055, 0.12),
            vec3<f32>(0.045, 0.045, 0.05),
            vec3<f32>(0.07, 0.09, 0.05),
            vec3<f32>(0.18, 0.18, 0.17),
            vec3<f32>(0.06, 0.11, 0.22),
            vec3<f32>(0.28, 0.22, 0.15)
        );
        return jackets[u32(floor(h5 * 6.0)) % 6u] * mix(0.84, 1.16, h3) * shade;
    }
    if material == ATHLETE_SHORTS || material == ATHLETE_SOCKS {
        var pants = array<vec3<f32>, 4>(
            vec3<f32>(0.035, 0.045, 0.085),
            vec3<f32>(0.035, 0.035, 0.040),
            vec3<f32>(0.075, 0.095, 0.145),
            vec3<f32>(0.15, 0.13, 0.10)
        );
        return pants[u32(floor(h3 * 4.0)) % 4u] * shade;
    }
    if material == ATHLETE_BOOTS {
        var shoes = array<vec3<f32>, 4>(
            vec3<f32>(0.04, 0.04, 0.045),
            vec3<f32>(0.55, 0.55, 0.54),
            vec3<f32>(0.06, 0.07, 0.11),
            vec3<f32>(0.16, 0.12, 0.09)
        );
        return shoes[u32(floor(h5 * 4.0)) % 4u] * shade;
    }
    let skin = dressHeader(DRESS_SKIN_TONES + u32(who.x + 0.5)).rgb;
    let hair = dressHeader(DRESS_HAIR_COLOURS + u32(who.y + 0.5)).rgb;
    if material == ATHLETE_SKIN {
        return mix(skin * shade, hair, texel.b * dressHeader(5u).w);
    }
    if material == ATHLETE_HAIR {
        // His hairline thins smoothly into the skin so close-up front-row fans avoid harsh aliased hairline steps.
        let alphaSoft = smoothstep(0.04, 0.96, texel.a);
        return mix(skin * (0.94 + 0.06 * alphaSoft), hairOnSkin(texel, skin, hair), alphaSoft * alphaSoft * (3.0 - 2.0 * alphaSoft));
    }
    return texel.rgb;
}

// How the surface runs across the screen. Taken before any branch, where neighbouring pixels still agree.
struct Steps {
    worldX: vec3<f32>,
    worldY: vec3<f32>,
    uvX: vec2<f32>,
    uvY: vec2<f32>,
    bindX: vec3<f32>,
    bindY: vec3<f32>,
}

fn stepsOf(input: VertexOutput) -> Steps {
    return Steps(dpdx(input.world), dpdy(input.world), dpdx(input.uv), dpdy(input.uv), dpdx(input.bind), dpdy(input.bind));
}

// Players, officials and spectators.
fn personColour(input: VertexOutput, normal: vec3<f32>, steps: Steps) -> vec4<f32> {
    let dpdxWorld = steps.worldX;
    let dpdyWorld = steps.worldY;
    let duvdx = steps.uvX;
    let duvdy = steps.uvY;
    let dBindDx = steps.bindX;
    let dBindDy = steps.bindY;
    if input.textured == 2u && max(length(dpdxWorld), length(dpdyWorld)) > CROWD_MATTE {
        let texel = textureSampleGrad(athleteAlbedo, athleteSampler, input.uv, duvdx, duvdy);
        let dressed = crowdDress(texel, input.surface, input.official, input.tint, input.run);
        let ao = mix(CROWD_FLOOR_LIGHT, 1.0, smoothstep(0.25, 1.15, input.bind.y));
        return vec4<f32>(shadeMatte(dressed.rgb * mix(1.0, ao, 0.35), normal, input.world, ao, sunlightVisibility(input.world, normal)), dressed.a);
    }
    var texel = textureSampleGrad(athleteAlbedo, athleteSampler, input.uv, duvdx, duvdy);
    let skin = input.textured == 1u && input.surface == ATHLETE_SKIN;
    let onHead = smoothstep(1.48, 1.56, input.bind.y);
    let onBody = 1.0 - onHead;
    if skin && onBody > 0.001 {
        // The baked skin atlas carries sharp narrow cavity/vein stripes from anatomy.py (hollow/fold/vein) that read
        // like scars at close range. Filter albedo shade and vein tint toward a broad mip (~2.5 cm) below the neck so
        // natural sun-tan and macro shading survive while painted scar lines disappear; facial detail stays 100% crisp.
        let broadTexel = textureSampleLevel(athleteAlbedo, athleteSampler, input.uv, 4.5);
        texel.r = mix(texel.r, broadTexel.r, 0.88 * onBody);
        texel.a = mix(texel.a, broadTexel.a, 0.88 * onBody);
    }
    var albedo: vec4<f32>;
    if input.textured == 2u {
        albedo = crowdDress(texel, input.surface, input.official, input.tint, input.run);
    } else {
        albedo = dressAthlete(texel, input.surface, input.official, input.bind, dBindDx, dBindDy);
    }
    let detail = textureSampleGrad(athleteDetail, athleteSampler, input.uv, duvdx, duvdy);
    var mapped = detail.rgb * 2.0 - 1.0;
    if skin {
        // Real athletic musculature is carried by our 3D sculpted mesh, welded smooth normals, and live DQS +
        // pose-space flexion. Below the neck, filter the baked normal map to a soft dermis-like broad mip and keep
        // its amplitude gentle so muscles read as smooth organic volume under skin rather than carved scars.
        let defScale = clamp(dressValue(dressSlot(input.official), 5u).w, 0.65, 1.25);
        let flex = input.bend.x;
        if onBody > 0.001 {
            let softDetail = textureSampleLevel(athleteDetail, athleteSampler, input.uv, 4.0);
            let softMapped = softDetail.rgb * 2.0 - 1.0;
            mapped = mix(mapped, softMapped, 0.90 * onBody);
        }
        let onArm = smoothstep(0.14, 0.19, abs(input.bind.x)) * smoothstep(0.84, 0.94, input.bind.y) * onBody;
        let onLeg = 1.0 - smoothstep(0.82, 0.92, input.bind.y);
        let regional = mix(mix(0.28, 0.24, onLeg), 0.16, onArm);
        let reliefGain = mix(regional * defScale * (1.0 + 0.22 * flex), 1.0, onHead);
        mapped = vec3<f32>(mapped.xy * reliefGain, max(mapped.z, 0.5));
    }
    if input.textured == 2u {
        mapped = vec3<f32>(mapped.xy * CROWD_RELIEF, mapped.z);
    }
    let cloth = input.surface == ATHLETE_JERSEY || input.surface == ATHLETE_SHORTS || input.surface == ATHLETE_SOCKS;
    var hollow = 0.0;
    if cloth && input.textured == 1u {
        let loops = knit(input.uv, duvdx, duvdy);
        mapped = vec3<f32>(mapped.xy - loops.xy, mapped.z);
        albedo = vec4<f32>(albedo.rgb * (1.0 - KNIT_SHADE * loops.z), albedo.a);
    } else if cloth && input.textured == 2u {
        // Subtle woven cotton/jersey textile micro-relief & gentle drape variation on close-up front-row spectators.
        let loops = knit(input.uv, duvdx, duvdy);
        let weaveAmp = 0.65;
        let clothDrape = materialNoise(input.world.xz * 7.5 + vec2<f32>(input.world.y * 9.0, 2.3)) - 0.5;
        let clothFine = materialNoise(input.world.xz * 32.0 + vec2<f32>(input.world.y * 36.0, 6.7)) - 0.5;
        mapped = vec3<f32>(mapped.xy - loops.xy * weaveAmp + vec2<f32>(clothDrape, clothFine) * 0.16, mapped.z);
        albedo = vec4<f32>(albedo.rgb * (1.0 - KNIT_SHADE * 0.65 * loops.z + clothDrape * 0.07), albedo.a);
    }
    var surfaceNormal = relieved(normal, mapped, dpdxWorld, dpdyWorld, duvdx, duvdy);
    if cloth && input.textured == 1u {
        let crease = creases(input.bind, input.bend, max(length(dBindDx), length(dBindDy)));
        // The relief lives on the unposed body; the screen's own steps over both carry its slope to the posed one.
        surfaceNormal = creased(surfaceNormal, vec2<f32>(dot(crease.xyz, dBindDx), dot(crease.xyz, dBindDy)), dpdxWorld, dpdyWorld);
        hollow = crease.w;
    }
    if skin {
        surfaceNormal = skinCells(surfaceNormal, input.bind, max(length(dBindDx), length(dBindDy)));
    }
    // Everyday cotton and denim: the shorts' woven sheen made trousers look like patent leather.
    let everyday = input.textured == 2u && input.surface != ATHLETE_SKIN && input.surface != ATHLETE_EYES;
    let roughness = clamp(select(detail.a, max(detail.a, 0.84), everyday), 0.18, 1.0);
    // People in a full stand shade each other: light reaches heads and shoulders and little of it the laps and legs.
    // On a player's kit the flanks of a fold see less of the sky than its crest; without this, cloth in the shade
    // shows no folds at all, because the sky lights it from everywhere.
    let foldLight = select(1.0, clamp(1.0 - FOLD_OCCLUSION * (1.0 - mapped.z / max(length(mapped), 0.001)), 0.55, 1.0) * (1.0 - 0.28 * hollow), cloth);
    let ao = select(foldLight, mix(CROWD_FLOOR_LIGHT, 1.0, smoothstep(0.25, 1.15, input.bind.y)), input.textured == 2u);
    let litAthlete = shadeAthlete(albedo.rgb * select(1.0, mix(1.0, ao, 0.35), input.textured == 2u), surfaceNormal, normal, input.world, roughness, input.surface, texel.a, ao);
    return vec4<f32>(litAthlete, albedo.a);
}

fn builtColour(input: VertexOutput, normal: vec3<f32>, steps: Steps) -> vec4<f32> {
    let kit = shadeKit(input, normal, steps.worldX, steps.worldY, steps.uvX, steps.uvY);
    // A lit screen makes its own light. Alpha over one tells the output pass that contact shade cannot dim it.
    return vec4<f32>(kit.colour, select(1.0, 2.0, input.surface == KIT_LED || input.surface == KIT_LAMP));
}

// What is built, and what has only the colour of its vertices.
fn sceneColour(input: VertexOutput) -> vec4<f32> {
    let normal = normalize(input.normal);
    if input.surface >= 16u {
        return builtColour(input, normal, stepsOf(input));
    }
    let standMacro = materialNoise(input.world.xz * 0.14 + vec2<f32>(input.world.y * 0.18, 2.7));
    let standMeso = materialNoise(input.world.xz * 0.75 + vec2<f32>(-input.world.y * 0.52, 6.1));
    let standWeather = standMacro * 0.62 + standMeso * 0.38;
    let standBase = input.color.rgb * (0.90 + 0.16 * standWeather);
    let standRoughness = clamp(0.84 + (0.5 - standWeather) * 0.14, 0.68, 0.98);
    let standAo = mix(0.86, 1.0, smoothstep(0.0, 1.2, input.world.y)) * (0.94 + 0.06 * standMeso);
    return vec4<f32>(shadeMaterial(standBase, normal, input.world, standRoughness, 0.0, standAo, sunlightVisibility(input.world, normal), IN_BOWL), input.color.a);
}

struct OpaqueFragment {
    @location(0) colour: vec4<f32>,
    @location(1) velocity: vec2<f32>,
}

struct SceneFragment {
    @location(0) colour: vec4<f32>,
    @location(1) velocity: vec2<f32>,
    @builtin(sample_mask) coverage: u32,
}

fn dynamicVelocity(input: VertexOutput) -> vec2<f32> {
    if input.currClip.w <= 1e-5 || input.prevClip.w <= 1e-5 {
        return vec2<f32>(DYNAMIC_SENTINEL, DYNAMIC_SENTINEL);
    }
    let currNdc = input.currClip.xy / input.currClip.w;
    let prevNdc = input.prevClip.xy / input.prevClip.w;
    let currUv = vec2<f32>(currNdc.x * 0.5 + 0.5, 0.5 - currNdc.y * 0.5);
    let prevUv = vec2<f32>(prevNdc.x * 0.5 + 0.5, 0.5 - prevNdc.y * 0.5);
    return prevUv - currUv;
}

// Hair alpha becomes MSAA coverage inside the opaque pass: strands and a soft hairline keep correct depth without
// sorting or a separate blended layer. A 2x2 ordered dither spreads four samples into sixteen levels, and the
// covered samples rotate per pixel so neighbouring pixels do not drop the same sample positions.
fn hairCoverage(alpha: f32, pixel: vec2<f32>) -> u32 {
    let cell = (u32(pixel.x) & 1u) + 2u * (u32(pixel.y) & 1u);
    var dither = array<f32, 4>(0.125, 0.625, 0.875, 0.375);
    let samples = u32(clamp(floor(alpha * 4.0 + dither[cell]), 0.0, 4.0));
    let filled = (1u << samples) - 1u;
    return ((filled << cell) | (filled >> (4u - cell))) & 15u;
}

// Each kind of thing has a pipeline of its own, which says what it is so that the compiler drops the rest: the one that
// comes with Windows takes several times longer for one long shader than for its parts.
@fragment fn fs(input: VertexOutput) -> OpaqueFragment {
    return OpaqueFragment(sceneColour(input), dynamicVelocity(input));
}

@fragment fn fsGround(input: VertexOutput) -> OpaqueFragment {
    let colour = vec4<f32>(shadePitch(input.world, input.surface, dpdx(input.world), dpdy(input.world)), input.color.a);
    return OpaqueFragment(colour, dynamicVelocity(input));
}

@fragment fn fsBall(input: VertexOutput) -> OpaqueFragment {
    let colour = vec4<f32>(shadeMatchBall(input.uv, normalize(input.normal), input.world), 1.0);
    return OpaqueFragment(colour, dynamicVelocity(input));
}

@fragment fn fsAthlete(input: VertexOutput) -> OpaqueFragment {
    var athlete = input;
    athlete.textured = 1u;
    return OpaqueFragment(personColour(athlete, normalize(input.normal), stepsOf(input)), dynamicVelocity(input));
}

@fragment fn fsCrowd(input: VertexOutput) -> OpaqueFragment {
    var spectator = input;
    spectator.textured = 2u;
    return OpaqueFragment(personColour(spectator, normalize(input.normal), stepsOf(input)), dynamicVelocity(input));
}

// Hair, beards and long sleeves.
@fragment fn fsWorn(input: VertexOutput) -> SceneFragment {
    var athlete = input;
    athlete.textured = 1u;
    let colour = personColour(athlete, normalize(input.normal), stepsOf(input));
    let coverage = select(15u, hairCoverage(colour.a, input.clipPosition.xy), input.surface == ATHLETE_HAIR);
    return SceneFragment(colour, dynamicVelocity(input), coverage);
}

@fragment fn fsLeaves(input: VertexOutput) -> SceneFragment {
    var leaf = input;
    leaf.surface = FOLIAGE;
    let normal = normalize(input.normal);
    let colour = builtColour(leaf, normal, stepsOf(input));
    // Leaves thin out towards the crown's outline, which hides that the crown is a few dozen triangles.
    let facing = abs(dot(normal, normalize(camera.position.xyz - input.world)));
    let leaves = 0.6 * leafNoise(input.world, LEAF_CLUMP) + 0.4 * leafNoise(input.world, LEAF_FINE);
    let coverage = hairCoverage(smoothstep(0.52, 0.62, leaves + 0.40 * facing), input.clipPosition.xy);
    return SceneFragment(colour, dynamicVelocity(input), coverage);
}

// Blended kit geometry outputs premultiplied colour so glass keeps its tint while letting the scene through.
@fragment fn fsBlended(input: VertexOutput) -> @location(0) vec4<f32> {
    let normal = normalize(input.normal);
    let kit = shadeKit(input, normal, dpdx(input.world), dpdy(input.world), dpdx(input.uv), dpdy(input.uv));
    return vec4<f32>(kit.colour * kit.alpha, kit.alpha);
}
