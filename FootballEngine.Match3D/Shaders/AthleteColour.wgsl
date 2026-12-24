// The colours of a man from the neutral atlas, shared by the match and the portraits so a player keeps his face.
// The blood paint_atlas.py gives ordinary skin (athlete.json, skinTone.blood). Below it, over a vein, the tint turns
// the other way.
const SKIN_BLOOD: f32 = 0.2;
const STUBBLE_ROOT: f32 = 0.45;
const SKIN_LUMINANCE = vec3<f32>(0.2126, 0.7152, 0.0722);

struct Complexion {
    skin: vec3<f32>,
    hair: vec3<f32>,
    flush: vec3<f32>,
    // Where the painted rank starts to darken the skin, over how much of it, and how dense the style is.
    beardThreshold: f32,
    beardEdge: f32,
    beardShadow: f32,
    beardCover: f32,
    brow: f32,
};

// A bleached haircut on dark skin is dyed; brows and beard keep the dark they grew with.
fn grownColour(skin: vec3<f32>, hair: vec3<f32>) -> vec3<f32> {
    return mix(min(skin * 0.3, hair), hair, smoothstep(0.08, 0.26, dot(skin, SKIN_LUMINANCE)));
}

fn skinColour(texel: vec4<f32>, who: Complexion) -> vec3<f32> {
    let shade = texel.r * 2.0;
    let blood = (texel.a - SKIN_BLOOD) / (1.0 - SKIN_BLOOD);
    let bare = who.skin * shade * mix(vec3<f32>(1.0), who.flush, blood);
    // The beard style decides where the painted rank darkens the skin: from a faint shadow to a full growth.
    // Stubble has no edge to see: it thins out over twice the width a grown beard ends in.
    let grownOut = smoothstep(0.55, 0.8, who.beardShadow);
    let edge = who.beardEdge * mix(2.4, 1.0, grownOut);
    let beard = who.beardShadow * smoothstep(who.beardThreshold, who.beardThreshold + edge, texel.g);
    // Hair between the skin's own pores, not a coat of paint: the cover leaves skin showing, and the growth keeps
    // the skin's shading instead of darkening toward black.
    let grown = grownColour(who.skin, who.hair);
    // Hair cut to the skin is seen end on and shows its root, darker than the same hair grown out.
    let root = grown * mix(STUBBLE_ROOT, 1.0, grownOut);
    return mix(mix(bare, root * mix(0.85, 1.05, shade), beard * who.beardCover), grown, texel.b * who.brow);
}

// A short cut lets the scalp show through: density mixes the hair with the skin beneath it. What shows between hairs
// lies in their shade, so the scalp left over counts twice; mixed evenly, black hair clipped short looked bald.
fn hairOnSkin(texel: vec4<f32>, skin: vec3<f32>, hair: vec3<f32>) -> vec3<f32> {
    let bare = 1.0 - texel.g;
    let strand = mix(hair, grownColour(skin, hair), texel.b);
    return mix(strand, skin, bare * bare) * texel.r * 2.0;
}

// The atlas paints one brown iris; its redness over blue tells it from the white and the pupil. A man's own colour
// follows his skin and hair: dark brown for most of the world, down to grey blue only where both are fair.
const PAINTED_IRIS: f32 = 0.107;
const IRIS_DARK = vec3<f32>(0.050, 0.021, 0.009);
const IRIS_BROWN = vec3<f32>(0.115, 0.055, 0.022);
const IRIS_FAIR = vec3<f32>(0.115, 0.175, 0.215);

fn eyeColour(texel: vec4<f32>, skin: vec3<f32>, hair: vec3<f32>) -> vec3<f32> {
    let iris = smoothstep(0.40, 0.62, (texel.r - texel.b) / max(texel.r, 0.004));
    let fairSkin = smoothstep(0.22, 0.48, dot(skin, SKIN_LUMINANCE));
    let fairHair = smoothstep(0.03, 0.16, dot(hair, SKIN_LUMINANCE));
    let own = mix(mix(IRIS_DARK, IRIS_BROWN, fairSkin), IRIS_FAIR, fairSkin * fairHair);
    return mix(texel.rgb, own * texel.r / PAINTED_IRIS, iris);
}
