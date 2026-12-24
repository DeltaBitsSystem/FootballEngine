// The colours of a man from the neutral atlas, shared by the match and the portraits so a player keeps his face.
// The blood paint_atlas.py gives ordinary skin (athlete.json, skinTone.blood). Below it, over a vein, the tint turns
// the other way.
const SKIN_BLOOD: f32 = 0.2;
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

fn skinColour(texel: vec4<f32>, who: Complexion) -> vec3<f32> {
    let shade = texel.r * 2.0;
    let blood = (texel.a - SKIN_BLOOD) / (1.0 - SKIN_BLOOD);
    let bare = who.skin * shade * mix(vec3<f32>(1.0), who.flush, blood);
    // The beard style decides where the painted rank darkens the skin: from a faint shadow to a full growth.
    let beard = who.beardShadow * smoothstep(who.beardThreshold, who.beardThreshold + who.beardEdge, texel.g);
    // Hair between the skin's own pores, not a coat of paint: the cover leaves skin showing, and the growth keeps
    // the skin's shading instead of darkening toward black.
    // A bleached haircut on dark skin is dyed; brows and beard keep the dark they grew with.
    let grown = mix(who.skin * 0.3, who.hair, smoothstep(0.08, 0.26, dot(who.skin, SKIN_LUMINANCE)));
    return mix(mix(bare, grown * mix(0.85, 1.05, shade), beard * who.beardCover), grown, texel.b * who.brow);
}

// A short cut lets the scalp show through: density mixes the hair with the skin beneath it.
fn hairOnSkin(texel: vec4<f32>, skin: vec3<f32>, hair: vec3<f32>) -> vec3<f32> {
    return mix(skin, hair, texel.g) * texel.r * 2.0;
}
