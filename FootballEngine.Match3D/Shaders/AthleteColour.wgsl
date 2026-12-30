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
    // Eyebrows retain crisp definition across all complexions: deeper than sun-bleached fair hair and noticeably
    // darker than deep melanin skin so brows always frame the eyes cleanly.
    let browLum = dot(grown, SKIN_LUMINANCE);
    let skinLum = dot(who.skin, SKIN_LUMINANCE);
    let fairBrow = grown * mix(0.82, 0.46, smoothstep(0.08, 0.32, browLum));
    let browTint = mix(min(fairBrow, who.skin * 0.40), fairBrow, smoothstep(0.03, 0.16, skinLum));
    return mix(mix(bare, root * mix(0.85, 1.05, shade), beard * who.beardCover), browTint, texel.b * who.brow);
}

// A short cut lets the scalp show through: density mixes the hair with the skin beneath it. What shows between dark
// hairs lies in their shade, while fair hair mixes more linearly so blond fades stay warm instead of turning olive.
fn hairOnSkin(texel: vec4<f32>, skin: vec3<f32>, hair: vec3<f32>) -> vec3<f32> {
    let bare = clamp(1.0 - texel.g, 0.0, 1.0);
    let strand = mix(hair, grownColour(skin, hair), texel.b);
    let hairLum = dot(strand, SKIN_LUMINANCE);
    let exp = mix(1.9, 1.15, smoothstep(0.02, 0.25, hairLum));
    return mix(strand, skin, pow(bare, exp)) * texel.r * 2.0;
}

// The atlas paints one brown iris; its redness over blue tells it from the white and the pupil. A man's own colour
// follows his skin and hair: rich dark espresso for most of the world, warm chestnut and hazel for medium tones,
// and deep slate-blue only where both skin and hair are fair.
const PAINTED_IRIS: f32 = 0.107;
const IRIS_DARK = vec3<f32>(0.056, 0.026, 0.011);
const IRIS_BROWN = vec3<f32>(0.125, 0.062, 0.024);
const IRIS_HAZEL = vec3<f32>(0.105, 0.100, 0.040);
const IRIS_FAIR = vec3<f32>(0.105, 0.172, 0.220);

fn eyeColour(texel: vec4<f32>, skin: vec3<f32>, hair: vec3<f32>) -> vec3<f32> {
    let iris = smoothstep(0.38, 0.60, (texel.r - texel.b) / max(texel.r, 0.004));
    let skinLum = dot(skin, SKIN_LUMINANCE);
    let fairSkin = smoothstep(0.20, 0.48, skinLum);
    let fairHair = smoothstep(0.03, 0.16, dot(hair, SKIN_LUMINANCE));
    let warmHair = smoothstep(0.02, 0.10, hair.r - hair.b);
    let mid = mix(IRIS_BROWN, IRIS_HAZEL, warmHair * 0.65);
    let own = mix(mix(IRIS_DARK, mid, fairSkin), IRIS_FAIR, fairSkin * fairHair);
    // Warm orbital shade keeps sclera natural against deep melanin tones so eyes never pop like chalk stickers.
    let scleraTone = texel.rgb * mix(vec3<f32>(0.64, 0.60, 0.57), vec3<f32>(0.95, 0.94, 0.92), smoothstep(0.025, 0.24, skinLum));
    return mix(scleraTone, own * texel.r / PAINTED_IRIS, iris);
}
