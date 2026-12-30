"""Step 3b: paint the athlete atlas from 3D surface samples; every pixel is generated here.

python3 Tools/MatchViewer3D/ProAthlete/paint_atlas.py
Reads Pro-Athlete/surface-sample.npz, writes player-albedo.png and player-normal-roughness.png (4096 RGBA).
Normals are tangent-space in the runtime's glTF UV frame: +X along +U, +Y along +V (image rows downward).

The albedo atlas holds no team or player colour. Each material stores a neutral shade and masks, and the renderer
colours them per instance from the player's appearance and his club's kit (AthleteSurface.wgsl). Channels are
linear values; the PNG stores them sRGB-encoded because the runtime samples the atlas as sRGB.

  textiles (jersey, shorts, socks, sleeve)  R shade/2   G trim mask        B 0               A 1
  trim                                      R shade/2   G 1                B boot sole       A 1
  skin (body, face, arm, leg)               R shade/2   G beard rank       B brow/scalp mask A blood under the skin
  hair, beard                               R shade/2   G hair density     B beard          A coverage
  boots                                     R shade/2   G accent zone      B neutral part    A 1
  eyes                                      colour                                           A lid openness
  numerals                                  0           G outline          0                 A glyph
"""
import importlib.util, json, multiprocessing, sys, time
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('pa_common', Path(__file__).with_name('common.py'))
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
sys.path.insert(0, str(Path(__file__).parent))
from anatomy import Anatomy
import hair_groom as G
LOOK = json.loads(C.PARAMS_PATH.read_text())['look']
CAT = json.loads(Path(__file__).with_name('appearance.json').read_text())
STYLES = json.loads((C.OUT / 'styles-report.json').read_text())
SIZE = 4096
H = SIZE
T = SIZE // 4
S = np.load(C.OUT / 'surface-sample.npz')
L = {k: np.array(v) for k, v in json.loads(str(S['landmarks'])).items()}
started = time.time()

# ---------------------------------------------------------------- rasterisation
OBJS = json.loads(str(S['objects']))
pos = np.zeros((H, SIZE, 3), np.float32)
nrm = np.zeros((H, SIZE, 3), np.float32)
obj = np.full((H, SIZE), -1, np.int8)
attrs = {}
for oi, key in enumerate(OBJS):
    uv = S[f'{key}_uv'] * SIZE
    P, N = S[f'{key}_pos'], S[f'{key}_nrm']
    extra = {k[len(key) + 1:]: S[k] for k in S.files if k.startswith(key + '_fe_')}
    for name in extra:
        attrs.setdefault(name, np.zeros((H, SIZE), np.float32))
    for t in range(len(uv)):
        a, b, c = uv[t]
        x0, x1 = int(max(0, np.floor(min(a[0], b[0], c[0]) - 1))), int(min(SIZE - 1, np.ceil(max(a[0], b[0], c[0]) + 1)))
        y0, y1 = int(max(0, np.floor(min(a[1], b[1], c[1]) - 1))), int(min(H - 1, np.ceil(max(a[1], b[1], c[1]) + 1)))
        ys, xs = np.mgrid[y0:y1 + 1, x0:x1 + 1]
        px, py = xs + .5, ys + .5
        d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(d) < 1e-12:
            continue
        w0 = ((b[1] - c[1]) * (px - c[0]) + (c[0] - b[0]) * (py - c[1])) / d
        w1 = ((c[1] - a[1]) * (px - c[0]) + (a[0] - c[0]) * (py - c[1])) / d
        w2 = 1 - w0 - w1
        # A small tolerance closes cracks between triangles of one island; it is bounded and the weights clamped,
        # because on sliver triangles an area-scaled tolerance extrapolates attributes far outside the face.
        eps = min(.5 / max(1e-6, np.sqrt(abs(d))), .08)
        inside = (w0 >= -eps) & (w1 >= -eps) & (w2 >= -eps)
        if not inside.any():
            continue
        yy, xx = ys[inside], xs[inside]
        W = np.clip(np.stack([w0[inside], w1[inside], w2[inside]], 1), 0, 1)
        W /= W.sum(1, keepdims=True)
        pos[yy, xx] = W @ P[t]
        n = W @ N[t]
        nrm[yy, xx] = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-8)
        obj[yy, xx] = oi
        for name, v in extra.items():
            attrs[name][yy, xx] = W @ v[t]
print(f'rasterised in {time.time() - started:.1f}s', flush=True)
mask = obj >= 0
tile_x = np.arange(SIZE)[None, :] // T
tile_y = np.arange(H)[:, None] // T
tile_img = tile_y * 4 + tile_x


def region(key):
    return obj == OBJS.index(key)


def kind(prefix):
    return np.isin(obj, [i for i, k in enumerate(OBJS) if k.startswith(prefix)])


# ---------------------------------------------------------------- noise
def hash3(i, j, k, seed):
    h = (i * 73856093) ^ (j * 19349663) ^ (k * 83492791) ^ (seed * 2654435761)
    h = (h ^ (h >> 13)) * 1274126177
    return ((h ^ (h >> 16)) & 0xFFFFFF).astype(np.float32) / 0xFFFFFF


def vnoise(p, freq, seed=0):
    q = p * freq
    i = np.floor(q).astype(np.int64); f = q - i
    u = f * f * (3 - 2 * f)
    out = 0
    for dx in (0, 1):
        for dy in (0, 1):
            for dz in (0, 1):
                w = (u[..., 0] if dx else 1 - u[..., 0]) * (u[..., 1] if dy else 1 - u[..., 1]) * (u[..., 2] if dz else 1 - u[..., 2])
                out = out + w * hash3(i[..., 0] + dx, i[..., 1] + dy, i[..., 2] + dz, seed)
    return out * 2 - 1


def fbm(p, freq, octaves=4, seed=0):
    total, amp, norm = 0, 1, 0
    for o in range(octaves):
        total = total + amp * vnoise(p, freq * 2 ** o, seed + o); norm += amp; amp *= .5
    return total / norm


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def srgb_to_linear(c):
    c = np.asarray(c, np.float32) / 255
    return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)


def gauss(p, centre, radius):
    return np.exp(-np.sum((p - centre) ** 2, axis=-1) / (2 * radius ** 2))


def spots(p, freq, chance, radius, seed):
    """Round marks scattered through space: at most one per cell of 1/freq metres, in `chance` of the cells, with a
    radius drawn from the given range. 1 at the middle of a mark, 0 outside it."""
    q = p * freq
    cell = np.floor(q).astype(np.int64)
    out = np.zeros(len(p), np.float32)
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                i, j, k = (cell + (dx, dy, dz)).T
                there = hash3(i, j, k, seed) < chance
                centre = np.stack([i, j, k], 1) + np.stack([hash3(i, j, k, seed + a) for a in (1, 2, 3)], 1)
                size = (radius[0] + (radius[1] - radius[0]) * hash3(i, j, k, seed + 4)) * freq
                d = np.linalg.norm(q - centre, axis=1) / size
                out = np.where(there, np.maximum(out, smooth(1.0, .45, d)), out)
    return out


def softened(values, valid, sigma):
    """Gaussian blur inside each atlas tile that only averages valid texels."""
    reach = int(3 * sigma)
    kernel = np.exp(-.5 * (np.arange(-reach, reach + 1) / sigma) ** 2).astype(np.float32)
    out = np.zeros_like(values)
    for y in range(0, H, T):
        for x in range(0, SIZE, T):
            tile = slice(y, y + T), slice(x, x + T)
            if not valid[tile].any():
                continue
            total, weight = np.where(valid[tile], values[tile], 0).astype(np.float32), valid[tile].astype(np.float32)
            for axis in (0, 1):
                total, weight = (sum(k * np.roll(a, i - reach, axis) for i, k in enumerate(kernel)) for a in (total, weight))
            out[tile] = total / np.maximum(weight, 1e-6)
    return out


# Four linear channels per texel, laid out per material as the module docstring lists.
channels = np.zeros((H, SIZE, 4), np.float32)
channels[..., 0] = .5
channels[..., 3] = 1
height = np.zeros((H, SIZE), np.float32)
rough = np.full((H, SIZE), .8, np.float32)


# ---------------------------------------------------------------- skin
m = region('skin'); p = pos[m]; n = nrm[m]
# Skin has two pigments. Melanin (the shade) varies broadly over a hand's width, darkens where the sun reaches and
# gathers in freckles and moles; blood (the flush) mottles it over centimetres and shows most where the skin is thin.
SK = LOOK['skinTone']
BODY = np.load(C.OUT / 'shapes' / 'base.npz')
ANATOMY = Anatomy(BODY['bones'], BODY['joints'], BODY['skin'].astype(float), BODY['triangles'])
limb = np.isin(tile_img, [C.ATLAS_TILES.index(t) for t in ('arm', 'leg')])[m]
leg = (tile_img == C.ATLAS_TILES.index('leg'))[m]


def relief(part):
    at, shift = part
    return *ANATOMY.height(at, shift), ANATOMY.creases(at)


wander = np.stack([vnoise(p, 48, 51 + i) for i in range(3)], 1) * SK['veinWander']
chunks = list(zip(np.array_split(p, 32), np.array_split(wander, 32)))
if 'fork' in multiprocessing.get_all_start_methods():
    with ProcessPoolExecutor(8, mp_context=multiprocessing.get_context('fork')) as pool:
        parts = list(pool.map(relief, chunks))
else:
    parts = [relief(c) for c in chunks]
form, blood, fold = (np.concatenate(x).astype(np.float32) for x in zip(*parts))
print(f'anatomy in {time.time() - started:.1f}s', flush=True)
# A furrow between muscles sees less of the sky than their crests, which no light in the game can work out from a
# normal map; what lies below its surroundings a centimetre off is painted a little darker.
field = np.zeros((H, SIZE), np.float32); field[m] = form
# Two texels of blur take out the facets the paths inherit from the mesh.
form = softened(field, region('skin'), 1.6)[m]; field[m] = form
hollow = np.clip((form - softened(field, region('skin'), SK['hollowPx'])[m]) / SK['hollowM'], -1, 1)
field = None
# Light in a stadium comes from everywhere and flattens true anatomical relief; painted steeper, it reads from the stand.
# An arm hangs in its own shade and is half as thick as a thigh, so it takes more.
on_arm = smooth(.14, .19, np.abs(p[:, 0])) * smooth(.62, .72, p[:, 2])
form *= SK['definition'] + (SK['definitionArm'] - SK['definition']) * on_arm
sunward = smooth(-.5, .7, n[:, 2] * .35 + np.abs(n[:, 0]) * .5 - n[:, 1] * .4) * np.where(leg, .6, 1)
freckles = spots(p, 150, .34, (.0006, .0013), 61) * smooth(.0, .5, fbm(p, 11, 2, 62)) * sunward
moles = spots(p, 17, .16, (.0009, .0019), 71)
speckle = smooth(.35, .8, vnoise(p, 520, 2)) * smooth(-.1, .5, vnoise(p, 14, 3))
shade = 1 + SK['broad'] * fbm(p, 9, 3, 1) + SK['blotch'] * fbm(p, 55, 3, 4) + .5 * SK['blotch'] * fbm(p, 240, 2, 8) - SK['speckle'] * speckle
shade *= (1 - SK['tan'] * sunward) * (1 - SK['freckle'] * freckles) * (1 - SK['mole'] * moles) * (1 + SK['hollow'] * hollow)
# Short hairs lie along the limb, thicker on the shins and the outside of the forearms.
bone = {}
for name, near, far in (('arm', 'forearm', 'hand'), ('leg', 'shin', 'foot')):
    bone[name] = ANATOMY.J[far] - ANATOMY.J[near]; bone[name] /= np.linalg.norm(bone[name])
strands = np.zeros(len(p), np.float32)
mirrored = np.abs(p) * (1, 0, 0) + p * (0, 1, 1)
for name, where in (('arm', limb & ~leg & (p[:, 2] < ANATOMY.J['forearm'][2] + .04)), ('leg', leg)):
    q = mirrored[where]
    q = q - np.outer(q @ bone[name], bone[name]) * .9
    q = q + .0006 * np.stack([vnoise(mirrored[where], 130, 81 + i) for i in range(3)], 1)
    strands[where] = smooth(.42, .8, vnoise(q, 900, 85))
strands *= np.where(leg, 1, sunward * smooth(ANATOMY.J['hand'][2] - .03, ANATOMY.J['hand'][2] + .05, p[:, 2]))
shade *= 1 - SK['hair'] * strands
# MakeHuman's eye joint sits behind the globe; the visible eyeball centre is measured on the eye mesh itself.
EP = S['eyes_pos'].reshape(-1, 3)
eyeL, eyeR = EP[EP[:, 0] > 0].mean(0), EP[EP[:, 0] < 0].mean(0)
EYE_R = float(np.linalg.norm(EP[EP[:, 0] > 0] - eyeL, axis=1).mean())
lips_w = attrs['fe_lips'][m]
lip_c = np.array(STYLES['lipCentre'])
MOUTH_HALF = STYLES['mouthHalfWidth']
front = p[:, 1] < eyeL[1] + .02
red = np.zeros(len(p), np.float32)
for sx in (1, -1):
    cheek = np.array([sx * (abs(eyeL[0]) + .014), eyeL[1] - .012, eyeL[2] - .034])
    red += .48 * gauss(p, cheek, .032)
    # Subtle warm blood around the inner eye corner and nostril wing gives life up close.
    inner_canthus = np.array([sx * (abs(eyeL[0]) - .015), eyeL[1] - .012, eyeL[2] - .001])
    red += .42 * gauss(p, inner_canthus, .0045)
red += .34 * gauss(p, np.array([0, lip_c[1] - .012, eyeL[2] - .028]), .014)
red += .42 * attrs['fe_ears'][m]
# The lip mask is narrow and soft-edged: a wide hard mask read as large painted lips at close cameras.
lw = smooth(LOOK['lipMask'][0], LOOK['lipMask'][1], lips_w)
# Natural lip anatomy: soft inner mouth parting crease, darkened mouth corners (commissures), and vertical lip lines.
lip_part = np.exp(-((p[:, 2] - lip_c[2]) / .0024) ** 2) * smooth(MOUTH_HALF + .005, MOUTH_HALF - .004, np.abs(p[:, 0])) * lw
commissure = np.zeros(len(p), np.float32)
for sx in (1, -1):
    commissure += gauss(p, np.array([sx * MOUTH_HALF, lip_c[1], lip_c[2]]), .0045)
# Subtle under-eye orbital shading, supratarsal upper eyelid crease, lower lid rim, and nasolabial/alar folds give
# close-up faces genuine anatomical structure instead of smooth recessed slits.
under_eye = np.zeros(len(p), np.float32)
lid_crease = np.zeros(len(p), np.float32)
lower_lid = np.zeros(len(p), np.float32)
nasolabial = np.zeros(len(p), np.float32)
for eye, sx in ((eyeL, 1), (eyeR, -1)):
    dx_e = (p[:, 0] - eye[0]) * sx
    dz_e = p[:, 2] - eye[2]
    front_e = smooth(-.15, -.55, n[:, 1])
    under_eye += np.exp(-((dx_e + .003) / .016) ** 2 - ((dz_e + .0115) / .0045) ** 2) * front_e
    lid_crease += np.exp(-((dx_e) / .0145) ** 2 - ((dz_e - .0072 - .0018 * np.cos(dx_e * 95)) / .0016) ** 2) * front_e
    lower_lid += np.exp(-((dx_e) / .013) ** 2 - ((dz_e + .0058) / .0014) ** 2) * front_e
    # Soft diagonal nasolabial fold running from nostril wing toward outer mouth corner.
    t_nl = np.clip((lip_c[2] + .026 - p[:, 2]) / .034, 0, 1)
    x_nl = sx * (.016 + .016 * t_nl)
    nasolabial += np.exp(-((p[:, 0] - x_nl) / .0042) ** 2) * smooth(0, .25, t_nl) * smooth(1.0, .65, t_nl) * front_e
# Blood shows through where skin is thin over a joint: knees, elbows and knuckles are redder than the limb around them.
uneven = .7 + .3 * fbm(p, 40, 2, 7)
joints = np.zeros(len(p), np.float32)
for centre in SK['joints'].values():
    reach = gauss(np.abs(p) * (1, 0, 0) + p * (0, 1, 1), np.array(centre), SK['jointRadius'])
    if reach.max() < .5:
        raise ValueError(f'A skin joint is off the body: {centre}')
    joints += reach
mottle = SK['blood'] * (1 + .65 * fbm(p, 32, 3, 23) + .3 * fbm(p, 140, 2, 24))
flush = np.maximum(LOOK['cheekFlush'] * np.clip(red, 0, 1), LOOK['lipFlush'] * lw)
flush = np.clip(mottle + flush + SK['jointFlush'] * np.clip(joints, 0, 1) * uneven, 0, 1)
# A vein carries dark blood: over it the skin turns cooler, not redder, and a shade darker.
flush *= 1 - SK['vein'] * blood
shade *= (1 - .04 * blood) * (1 - SK['fold'] * fold)
flush = np.clip(flush + .22 * fold, 0, 1)
shade *= (1 - LOOK['lipShade'] * lw) * (1 - .14 * lip_part) * (1 - .11 * np.clip(commissure, 0, 1))
shade *= (1 - .07 * np.clip(under_eye, 0, 1)) * (1 - .20 * np.clip(lid_crease, 0, 1)) * (1 - .06 * np.clip(nasolabial, 0, 1))
# What the head hides from the sky, painted because no light in the game knows it; soften on the lip vermilion
# border so lips never show a dark lip-liner ring inside beard cutouts.
closed = (1 - attrs['fe_open'][m]) * (1 - .55 * lw)
shade *= 1 - SK['closed'] * closed
flush = np.clip(flush + SK['closedFlush'] * closed, 0, 1)


def beard_rank(p, lips):
    """Shared with build_hair_styles.py: 1 on chin and moustache, lower on cheeks and sideburns, 0 outside the beard."""
    b = CAT['beard']
    out = b['outline']
    az = np.degrees(np.abs(np.arctan2(p[:, 0], -(p[:, 1] - STYLES['hairline']['centreY']))))
    dz = p[:, 2] - lip_c[2]
    top, bottom = np.interp(az, out['azimuthDeg'], out['top']), np.interp(az, out['azimuthDeg'], out['bottom'])
    soft_top = np.interp(az, out['azimuthDeg'], out['softTop'])
    inside = smooth(0, soft_top, top - dz) * smooth(0, b['softBottom'], dz - bottom) * smooth(*b['sideburnBack'][::-1], az)
    core = b['core']
    lower = 1 - core['side']
    weight = (1 - lower * smooth(*core['azimuthDeg'], az)) * (1 - lower * smooth(*core['belowChin'], dz))
    # Growth thins toward the lips and at the mouth's corners, where moustache and chin meet in a real beard.
    corner = np.exp(-((np.abs(p[:, 0]) - MOUTH_HALF) ** 2 + dz ** 2) / b['mouthCorner']['radius'] ** 2)
    clear = (1 - smooth(*b['lipClearance'], lips)) * (1 - b['mouthCorner']['depth'] * corner)
    return inside * weight * clear


# Follicle noise breaks the rank up at two scales so cheek lines and mouth borders fade organically into individual
# stubble hairs instead of terminating in a straight bar or stencilled oval cutout.
follicle = .65 * smooth(.10, .65, vnoise(p, 2600, 5)) + .35 * smooth(-.10, .60, vnoise(p, 950, 19))
rank = beard_rank(p, lips_w) * (1 - CAT['beard']['follicleDepth'] + CAT['beard']['follicleDepth'] * follicle)
patches = .6 * vnoise(p, CAT['beard']['patchFrequency'], 6) + .4 * vnoise(p, CAT['beard']['patchFrequency'] * 0.45, 18)
rank = rank * (.68 + .32 * smooth(-.55, .55, patches + 1.8 * (rank - .42)))
# Eyebrows are analytic in head space: organic medial head with upward strokes, arched body with angled hairs, tapering tail.
brow = np.zeros(len(p), np.float32)
for eye, sx in ((eyeL, 1), (eyeR, -1)):
    d = (p[:, 0] * sx) - abs(eye[0])
    h = p[:, 2] - eye[2]
    s = np.clip((d + .023) / .054, 0, 1)
    centre = LOOK['browHeight'] + .0048 * np.sin(np.pi * np.clip(s * 1.12, 0, 1)) - .0022 * s
    half = .0058 * (1 - s) + .0022 * s
    # Soft organic medial fade and feathered upper/lower brow boundary so brows never read as painted bars.
    edge_jitter = vnoise(p, 900, 15 + (sx > 0)) * .0009
    band = smooth(half + .0008, half * .28, np.abs(h - centre + edge_jitter)) * smooth(-.025, -.016, d) * smooth(.031, .016, d)
    # Directional brow hairs rotate from nearly vertical at the medial head to swept laterally along the arch and tail.
    angle = (1 - s) * 1.05 + s * 0.28
    u_hair = d * np.cos(angle) + h * np.sin(angle)
    v_hair = -d * np.sin(angle) + h * np.cos(angle)
    fine_hairs = smooth(-.15, .42, vnoise(np.stack([u_hair * 0.55, v_hair * 5.2, p[:, 1]], 1), 1750, 11 + (sx > 0)))
    clump_hairs = smooth(-.22, .48, vnoise(np.stack([u_hair * 0.80, v_hair * 3.0, p[:, 1]], 1), 900, 13 + (sx > 0)))
    hairs = .58 * fine_hairs + .42 * clump_hairs
    # Core of the brow is denser with crisp directional hair strokes so eyebrows clearly frame the eyes at every skin tone.
    core_density = smooth(half, half * .18, np.abs(h - centre))
    brow = np.maximum(brow, np.clip(band * (.58 * core_density + (.72 + .48 * core_density) * hairs), 0, 1) * (n[:, 1] < -.22))
# Lash line: a millimetre or so of each lid along the open eye, darkest above. Taking all the skin that lies on the globe
# painted the whole lid, which read as make-up.
lash = np.zeros(len(p), np.float32)
for eye in (eyeL, eyeR):
    on_globe = np.linalg.norm(p - eye, axis=1) < EYE_R + .0025
    q = p[on_globe]
    column = np.clip(((q[:, 0] - eye[0]) / .001 + 16).astype(int), 0, 32)
    shut = np.full((2, 33), np.nan)
    for k in range(33):
        z = np.sort(q[column == k, 2])
        if len(z) > 8:
            # The opening is the widest step in height with no skin in it.
            step = int(np.argmax(np.diff(z)))
            if z[step + 1] - z[step] > LOOK['lashWidth']:
                shut[:, k] = z[step + 1], z[step]
    known = np.flatnonzero(~np.isnan(shut[0]))
    if len(known) < 12:
        raise ValueError(f'The open eye was found across {len(known)} mm only')
    x = (q[:, 0] - eye[0]) / .001 + 15.5
    upper, lower = (np.interp(x, known, side[known]) for side in shut)
    reach = smooth(known[0] - 1.5, known[0] + 1, x) * smooth(known[-1] + 1.5, known[-1] - 1, x)
    above = smooth(LOOK['lashWidth'], .2 * LOOK['lashWidth'], q[:, 2] - upper) * (q[:, 2] > (upper + lower) / 2)
    below = .4 * smooth(.7 * LOOK['lashWidth'], 0, lower - q[:, 2]) * (q[:, 2] <= (upper + lower) / 2)
    lash[on_globe] = np.maximum(lash[on_globe], (above + below) * reach)
shade *= 1 - .8 * lash
# The scalp deep inside the classic hairline takes the hair colour, so a gap in a style's coverage reads as hair
# roots rather than bare skin. It stays clear of every style's own hairline, which the hair's fringe draws.
HL = STYLES['hairline']
az = np.degrees(np.abs(np.arctan2(p[:, 0], -(p[:, 1] - HL['centreY']))))
line = HL['top'] - np.interp(az, HL['azimuthDeg'], HL['drop'])
scalp = smooth(line + LOOK['scalpTint'][0], line + LOOK['scalpTint'][1], p[:, 2]) * (1 - smooth(.2, .6, attrs['fe_ears'][m]))
scalp *= .55 + .45 * smooth(-.3, .5, vnoise(p, 2200, 14))
nails = smooth(.3, .8, attrs['fe_nails'][m])
shade = shade * (1 - nails) + LOOK['nailShade'] * nails
channels[m, 0] = shade / 2
channels[m, 1] = rank
channels[m, 2] = np.maximum(.92 * brow, LOOK['scalpTintStrength'] * scalp)
channels[m, 3] = flush * (1 - nails)
tzone = gauss(p, np.array([0, eyeL[1] - .02, eyeL[2] + .03]), .025) + gauss(p, np.array([0, lip_c[1] - .015, eyeL[2] - .025]), .01)
# Lips carry subtle natural satin moisture contrast vs matte cheek skin while chin/jaw stay rougher.
under_chin = smooth(lip_c[2] - .015, lip_c[2] - .045, p[:, 2]) * smooth(-.1, -.6, n[:, 2])
rough[m] = np.clip(.61 - .045 * np.clip(tzone, 0, 1) - .095 * lw + .10 * under_chin - .22 * nails + .06 * rank + SK['roughness'] * fbm(p, 38, 3, 21) - SK['sweat'] * (.5 + .7 * smooth(-.2, .5, fbm(p, 16, 2, 22))), .48, .80)
# Fine pores, supratarsal eyelid crease, lower lid rim, subtle nasolabial fold, vertical lip creases and crisp brow relief.
pores = vnoise(p, 2600, 31) * .000048 * (1 - lw) * (1 - nails) + vnoise(p, 720, 32) * .000034
forehead = smooth(eyeL[2] + .028, eyeL[2] + .04, p[:, 2]) * smooth(eyeL[2] + .075, eyeL[2] + .06, p[:, 2]) * front
pores += forehead * np.sin(p[:, 2] * 1400 + 2 * vnoise(p, 80, 33)) * .000024
# Fine vertical lip micro-wrinkles and inner mouth-parting furrow make lips read as real skin instead of wax.
lip_lines = np.sin(p[:, 0] * 1650 + 1.8 * vnoise(p, 260, 36)) * .00011 * lw * (1 - lip_part)
height[m] = (pores + lip_lines - .00026 * lip_part - .00028 * np.clip(lid_crease, 0, 1)
             + .00010 * np.clip(lower_lid, 0, 1) - .00014 * np.clip(nasolabial, 0, 1)
             + .00032 * brow + form - SK['foldDepth'] * fold + (.00018 * moles + .000035 * strands) * (1 - nails))

# ---------------------------------------------------------------- eyes
EYE = CAT['eyes']
m = region('eyes'); p = pos[m]
eye_c = np.where((p[:, 0] > 0)[:, None], eyeL, eyeR)
d = p - eye_c; d /= np.maximum(np.linalg.norm(d, axis=1, keepdims=True), 1e-8)
ang = np.arccos(np.clip(-d[:, 1], -1, 1))
theta = np.arctan2(d[:, 2], d[:, 0])
iris_r, pupil_r = EYE['irisRadius'], EYE['pupilRadius']
# Warm off-white sclera with delicate peripheral redness/caruncle warmth so eyes never glow like paper stickers.
sclera_edge = smooth(.68, 1.35, ang)[:, None]
vein_fine = smooth(.45, .92, vnoise(p * np.array([1.0, 2.4, 2.4]), 650, 44))[:, None]
sclera = (srgb_to_linear(EYE['sclera']) * (1 - .14 * sclera_edge)
          + srgb_to_linear((195, 108, 98)) * ((.09 * sclera_edge + .04 * vein_fine * sclera_edge)))
# Detailed iris: radial stroma fibres, warm inner collarette ring, crisp dark limbal ring, and lower-iris light bounce.
radial = .66 + .34 * np.sin(theta * 54 + 2.8 * vnoise(p, 480, 41)) * (.45 + .55 * vnoise(p, 980, 42))
collarette = np.exp(-((ang - (pupil_r + (iris_r - pupil_r) * .36)) / .055) ** 2)[:, None]
lower_bounce = smooth(.15, -.35, d[:, 2])[:, None]
iris_col = srgb_to_linear(LOOK['irisTone']) * radial[:, None] * (0.92 + .42 * collarette + .38 * lower_bounce)
limbal = smooth(iris_r * .78, iris_r, ang)[:, None]
iris_col = iris_col * (1 - .74 * limbal)
iris = smooth(iris_r + .025, iris_r - .012, ang)[:, None]
pupil = smooth(pupil_r + .018, pupil_r - .012, ang)[:, None]
eye = sclera * (1 - iris) + iris_col * iris
eye = eye * (1 - pupil) + srgb_to_linear((5, 5, 6)) * pupil
# The upper lid and lashes cast a soft deep shadow over the top of the globe, and the socket shades the corners.
up = d[:, 2] - EYE['lidLine']
lid = smooth(0, EYE['lidSoftness'], up)
canthus = smooth(*EYE['cornerShade'][:2], np.abs(d[:, 0]))
occlusion = 1 - EYE['lidShade'] * lid - EYE['cornerShade'][2] * canthus
channels[m, :3] = eye * np.clip(occlusion, 0.12, 1.0)[:, None]
# The cornea's wet reflection lives where the lid leaves the globe open (AthleteSurface.wgsl).
channels[m, 3] = np.clip(1 - lid * 0.90, 0, 1)
rough[m] = .06


# ---------------------------------------------------------------- hair and beards
def strand_field(p, n, extra):
    """Strands run front to back over the crown, downward over the sides and along a tail or knot."""
    top = smooth(.35, .8, n[:, 2]) * (1 - extra)
    along_top = np.stack([p[:, 0], p[:, 1] * .08, p[:, 2]], 1)
    along_side = np.stack([p[:, 0], p[:, 1], p[:, 2] * .1], 1)
    coarse = top * vnoise(along_top, 2400, 51) + (1 - top) * vnoise(along_side, 2400, 52)
    # Individual strands: an anisotropic field twice as fine, stretched along the growth.
    fine = top * vnoise(along_top, 5200, 54) + (1 - top) * vnoise(along_side, 5200, 55)
    return coarse, fine


hair_styles = {h['id']: h for h in CAT['hair']}
LOCKS = CAT['locks']
lock_boxes = []
HAIRLINE = json.loads((C.OUT / 'kit-report.json').read_text())['hairline']
beard_styles = {b['id']: b for b in CAT['beard']['styles']}
fringe = CAT['fringeWidth']
for part in STYLES['parts']:
    key = C.sample_key(part['object'])
    if part['kind'] not in ('hair', 'beard'):
        continue
    m = region(key); p = pos[m]; n = nrm[m]
    extra = np.zeros(len(p), np.float32)
    strands, fine = strand_field(p, n, extra)
    clumps = fbm(p, 90, 3, 53)
    locks = np.zeros(len(p), np.float32)
    if part['kind'] == 'hair':
        style = hair_styles[part['id']]
        inside = attrs['fe_hair_inside'][m]
        # Fine organic follicle stippling belongs to clipped cuts (buzz, shaved, faded sides); lock-bearing fronts
        # use smooth strand feathering so 4x MSAA cutout never draws pepper dots on the forehead under a fringe.
        follicle_stipple = smooth(-.25, .55, vnoise(p, 4400, 59))
        has_locks = 'locks' in style
        micro_edge = fine if has_locks else (.55 * fine + .45 * (follicle_stipple * 2 - 1))
        # The coverage fringe is the hairline: solid inside, breaking into strands across the fringe width, so the
        # scalp shows through the way a real hairline thins out.
        cover = smooth(-fringe * (.65 if has_locks else 1.0), -.05 * fringe, inside + .5 * fringe * micro_edge)
        density = np.full(len(p), style['density'], np.float32)
        if not has_locks:
            # Buzz & shaved: individual short hair follicles stippled over scalp instead of a flat painted cap.
            density = density * (0.72 + 0.28 * follicle_stipple)
        if 'sideFade' in style:
            # A fade: the sides are clipped short, so the skin shows through until the hair grows out above.
            # Only the sides and the nape are clipped: the front keeps its full growth to the hairline.
            azimuth = np.degrees(np.abs(np.arctan2(p[:, 0], -(p[:, 1] - HAIRLINE['centreY']))))
            clipped = smooth(*CAT['fadeFromDeg'], azimuth) * (1 - smooth(*style['sideFade'], inside))
            density = style['density'] + (style['fadeDensity'] - style['density']) * clipped
            density *= (1.0 - clipped) + clipped * (0.78 + 0.22 * follicle_stipple)
        else:
            clipped = np.zeros(len(p), np.float32)
        # A real hairline thins over a centimetre or two: the scalp tints the first rows, so the edge is not a cap's.
        thin_floor, thin_depth = LOCKS['hairlineThin']
        density *= thin_floor + (1 - thin_floor) * smooth(-fringe * .7, thin_depth * fringe, inside + .5 * fringe * micro_edge)
        # Locks: combed hair groups into strands a few millimetres wide, long along the growth; curls stay round.
        stretch = 1.0 if style.get('curl') else LOCKS['stretch']
        top = smooth(.35, .8, n[:, 2]) * (1 - extra)
        along = np.where((top > .5)[:, None],
                         np.stack([p[:, 0], p[:, 1] / stretch, p[:, 2]], 1),
                         np.stack([p[:, 0], p[:, 1], p[:, 2] / stretch], 1))
        locks = fbm(along, 1 / LOCKS['width'], 2, 57)
        if style.get('curl'):
            # Tight curls gather into coils a few millimetres across: round ridged bumps that catch light on their
            # crowns and shade in between, so the volume reads as hair and not as a smooth cap.
            coil = CAT['coils']
            coils = 1 - np.abs(vnoise(p, coil['frequency'], 58))
            locks = locks + coil['contrast'] * (coils - .5) / LOCKS['contrast']
            height_extra = coils * coil['depth']
    else:
        style = beard_styles[part['id']]
        # Downward directional coarse beard hair strands break up the undercoat shell so it never reads as smooth felt.
        beard_strands = vnoise(np.stack([p[:, 0] * 1.15, p[:, 1] * 1.15, p[:, 2] * .16], 1), 3600, 66)
        beard_fine = vnoise(np.stack([p[:, 0], p[:, 1], p[:, 2] * .22], 1), 6200, 67)
        rank_b = attrs['fe_beard_rank'][m] * (.68 + .32 * smooth(-.45, .55, beard_strands))
        # The shell starts inside the skin's own beard shadow, so stubble fades out past its edge instead of a rim.
        start = style['threshold'] + CAT['beard']['shellInset']
        cover = smooth(start, start + CAT['beard']['shellEdge'], rank_b)
        # Toward its edge the shell's hair thins over the skin, which the shader mixes in where density falls.
        dense, edge_density = CAT['beard']['shellDensity'], CAT['beard']['shellEdgeDensity']
        density = (edge_density + (dense - edge_density) * smooth(start, start + 2.2 * CAT['beard']['shellEdge'], rank_b))
        density *= .82 + .18 * smooth(-.3, .6, beard_fine)
        strands = .5 * strands + .5 * beard_strands
        fine = .4 * fine + .6 * beard_fine
        locks = fbm(np.stack([p[:, 0], p[:, 1], p[:, 2] * .2], 1), 220, 2, 68)
    # Relief belongs to beards and coils. On a clipped head it read as blotches, and between combed locks, as worms
    # along the parting.
    depth = CAT['clippedRelief'] if part['kind'] == 'hair' and not style.get('curl') else 1
    shade = (1 + .45 * strands + .25 * depth * clumps) * (1 + .25 * smooth(.2, 1, fine)) * (1 + depth * LOCKS['contrast'] * locks)
    if part['kind'] == 'hair' and 'locks' in style and not style.get('curl'):
        # What shows between combed locks lies in their shade; clipped sides have nothing above them.
        shade = shade * (LOCKS['underLocks'] + (1 - LOCKS['underLocks']) * clipped)
    channels[m, 0] = np.clip(shade, 0, 2) / 2
    channels[m, 1] = density
    channels[m, 2] = part['kind'] == 'beard'
    channels[m, 3] = cover
    # Hair is a matte fibre mass at match distance; low roughness made the shell read as a helmet.
    rough[m] = .76 + .04 * clumps
    if part['kind'] == 'hair' and style.get('curl'):
        rough[m] = CAT['coils']['roughness'] + .04 * clumps
    height[m] = (strands * .00012 + clumps * .00015 + locks * depth * LOCKS['depth']) * density
    if part['kind'] == 'hair' and style.get('curl'):
        height[m] += height_extra * density

# The strips the combed locks are cut from: one set per cut, in the right part of its quarter tile.
hair_tiles = [i for i, n in enumerate(C.ATLAS_TILES) if n == 'hair']
for k, part in enumerate(q for q in STYLES['parts'] if q['kind'] == 'hair'):
    if 'locks' not in hair_styles[part['id']]:
        continue
    tile, half = hair_tiles[k // 4], T // 2
    x0 = tile % 4 * T + k % 2 * half + int(half * G.CARD_FROM)
    y0 = tile // 4 * T + k % 4 // 2 * half
    x1, y1 = (tile % 4 * T + k % 2 * half) + half, y0 + half
    style = hair_styles[part['id']]
    alpha, tone, relief = G.paint_strips(x1 - x0, y1 - y0, 900 + k, style.get('coil'))
    box = np.s_[y0:y1, x0:x1]
    channels[box] = np.stack([np.clip(tone, 0, 2) / 2, np.ones_like(tone), np.zeros_like(tone), alpha], -1)
    rough[box] = CAT['coils']['roughness'] if style.get('curl') else .66
    height[box] = relief * LOCKS['depth'] * (.72 if style.get('curl') else .55)
    lock_boxes.append((box, relief))

# Beard hair-tuft strips live in the right part of each beard half-tile (build_uv.py).
beard_tile = C.ATLAS_TILES.index('beard')
for k, part in enumerate(q for q in STYLES['parts'] if q['kind'] == 'beard'):
    style = beard_styles[part['id']]
    if style.get('cardCount', 0) <= 0:
        continue
    half = T // 2
    x0 = beard_tile % 4 * T + int(T * G.CARD_FROM)
    x1 = beard_tile % 4 * T + T
    y0 = beard_tile // 4 * T + k * half
    y1 = y0 + half
    alpha, tone, relief = G.paint_strips(x1 - x0, y1 - y0, 1200 + k, beard=True)
    box = np.s_[y0:y1, x0:x1]
    channels[box] = np.stack([np.clip(tone, 0, 2) / 2, np.full_like(tone, .94), np.ones_like(tone), alpha], -1)
    rough[box] = .76
    height[box] = relief * LOCKS['depth'] * .55
    lock_boxes.append((box, relief))

# ---------------------------------------------------------------- textiles (shade and masks; colour applied per kit)
OPENING_LOOPS = json.loads((C.OUT / 'kit-openings.json').read_text()) if (C.OUT / 'kit-openings.json').exists() else {}


def edge_distance(garment, p, coarse):
    """Exact distance from each texel to the nearest garment opening, and that opening's lateral offset.

    The per-vertex attribute is only a prefilter: interpolated across 2-5 cm cloth edges it cannot hold a 1.5 cm
    cuff, so texels near an edge are measured against the densified opening polylines."""
    dist, lateral = np.full(len(p), 1.0, np.float32), np.zeros(len(p), np.float32)
    pts, lats = [], []
    for loop in OPENING_LOOPS.get(garment, []):
        q = np.array(loop['points'], np.float32)
        r = np.roll(q, -1, 0)
        for t in np.linspace(0, 1, 8, endpoint=False):
            pts.append(q + (r - q) * t)
            lats.append(np.full(len(q), loop['lateral'], np.float32))
    if not pts:
        return coarse, np.zeros(len(p), np.float32)
    pts, lats = np.concatenate(pts), np.concatenate(lats)
    near = np.nonzero(coarse < .06)[0]
    for c in range(0, len(near), 4096):
        idx = near[c:c + 4096]
        d2 = ((p[idx, None, :] - pts[None, :, :]) ** 2).sum(-1)
        j = d2.argmin(1)
        dist[idx] = np.sqrt(d2[np.arange(len(idx)), j])
        lateral[idx] = lats[j]
    return dist, lateral




def ridged(q, freq, seed):
    """Cloth folds are ridges with soft valleys, not waves: a crease has a narrow crest and wide flanks. The crest is
    rounded, because a thread has thickness: a sharp one reads as a scratch across the shirt."""
    warp = .35 * vnoise(q, freq * .6, seed + 40)
    return (1 - np.sqrt(vnoise(q + warp[:, None] / freq, freq, seed) ** 2 + .035)) ** 2


def along_folds(p, direction, stretch):
    """Position squeezed along the fold's run, so noise sampled there makes creases that long."""
    d = np.asarray(direction, np.float32); d = d / np.linalg.norm(d)
    run = p @ d
    return p - run[:, None] * d * (1 - stretch)


def drape(garment, p):
    """Relief in metres of the folds a garment holds while it is worn. They follow where cloth is pulled and where it
    gathers: from the armpit across the chest, bunched above the waist, and hanging in flutes over the lower back.
    Laid out in body space, so a fold crosses a UV seam without a step."""
    F = LOOK['drape']
    x, y, z = p[:, 0], p[:, 1], p[:, 2]
    side = np.sign(x)
    if garment == 'jersey':
        body = 1 - smooth(.17, .22, np.abs(x))
        pulled = np.where((side > 0)[:, None], ridged(along_folds(p, (.62, 0, .78), .16), F['pullFrequency'], 301)[:, None],
                          ridged(along_folds(p, (-.62, 0, .78), .16), F['pullFrequency'], 302)[:, None])[:, 0]
        near_arm = smooth(.03, .15, np.abs(x)) * smooth(1.06, 1.2, z) * (1 - smooth(1.36, 1.44, z)) * body
        gathered = ridged(along_folds(p, (1, 0, .12), .22), F['gatherFrequency'], 303) * smooth(1.2, 1.0, z) * smooth(.9, .95, z)
        flutes = ridged(along_folds(p, (0, 0, 1), .14), F['fluteFrequency'], 304) * smooth(1.3, 1.12, z)
        sleeve = ridged(along_folds(p, (0, 1, .35), .3), F['gatherFrequency'], 305) * smooth(.17, .23, np.abs(x))
        return F['depth'] * (.9 * pulled * near_arm + .35 * gathered + .7 * flutes * body + .6 * sleeve)
    if garment == 'shorts':
        fan = np.where((side > 0)[:, None], ridged(along_folds(p, (.5, 0, -.87), .16), F['fluteFrequency'], 311)[:, None],
                       ridged(along_folds(p, (-.5, 0, -.87), .16), F['fluteFrequency'], 312)[:, None])[:, 0]
        waist = ridged(along_folds(p, (0, 0, 1), .2), F['gatherFrequency'], 313) * smooth(.88, .96, z)
        # The legs' panels meet in a tangle of small pieces between the thighs, where no fold could run on.
        apart = smooth(.03, .08, np.abs(x)) + smooth(.80, .86, z)
        return F['depth'] * (.8 * fan + .5 * waist) * np.clip(apart, 0, 1)
    if garment == 'socks':
        # A sock slips and bunches in rings above the boot; the calf stretches it smooth.
        return F['depth'] * .35 * ridged(along_folds(p, (1, .4, 0), .2), F['gatherFrequency'] * 1.6, 321) * (1 - smooth(.13, .2, z))
    return F['depth'] * .7 * ridged(along_folds(p, (0, 1, .3), .25), F['gatherFrequency'], 331)


pattern = np.ones((H, SIZE), np.float32)
accent = np.zeros((H, SIZE), np.float32)
m = region('jersey'); p = pos[m]; n = nrm[m]
# The knit is laid out in texel space: at 1.5 mm per texel a world-space knit finer than two texels averaged to
# nothing, and texture filtering removes a two-texel grain too, so the shirt read as coated rubber. A dot pique
# every four texels (about 6 mm) is the finest grain that survives; it fades out with the mips, as a real knit
# does with distance.
ty, tx = np.nonzero(m)
pique = np.cos(np.pi * tx / 2) * np.cos(np.pi * ty / 2)
# At a few metres a knit shows as sheen broken up over millimetres to centimetres, not as loops: the yarn tension
# varies across the fabric. This drift carries most of the cloth read at the bench and game cameras.
drift = fbm(p, 110, 3, 65); drift = (drift - drift.mean()) / (drift.std() + 1e-6)
# Yarn irregularity breaks the regular grid so the sheen does not moire.
yarn = (np.sin(tx * 12.9898 + ty * 78.233) * 43758.5453) % 1 - .5
zero = np.zeros(len(p), np.float32)
ed, lat = edge_distance('FE Jersey', p, attrs['fe_edge_dist'][m] if 'fe_edge_dist' in attrs else zero + 1)
edge_img = np.ones((H, SIZE), np.float32)
edge_img[m] = ed
# Side panels run from the underarm to the hem, cut along vertical seams about the torso axis; a tonal panel and a
# sunken seam give the shirt its cut-and-sewn construction without a printed design.
az = np.degrees(np.abs(np.arctan2(p[:, 0], -(p[:, 1] - LOOK['torsoAxisY']))))
# The panel ends in the armpit with a soft edge; hard height and width cutoffs printed polygon-shaped steps
# across the chest beside the armpit.
flank = (1 - smooth(LOOK['panelTop'] - .1, LOOK['panelTop'], p[:, 2])) * (1 - smooth(LOOK['panelMaxX'] - .025, LOOK['panelMaxX'], np.abs(p[:, 0])))
side = smooth(68, 74, az) * (1 - smooth(110, 116, az)) * flank
seam = (np.exp(-((az - 71) / 1.4) ** 2) + np.exp(-((az - 113) / 1.4) ** 2)) * flank
# Shoulder seam: front and back panels meet along the top of the shoulder, from the collar to the sleeve.
shoulder = (p[:, 2] > LOOK['panelTop']) & (n[:, 2] > .25) & (lat < .1)
seam = seam + np.exp(-((p[:, 1] - LOOK['shoulderSeamY']) / .0012) ** 2) * shoulder * (ed > .02)
# Sleeve cuffs are a contrasting rib; hem and cuff edges carry twin-needle topstitching.
outer = (attrs['fe_inner'][m] < .5) if 'fe_inner' in attrs else np.ones(len(p), bool)
# The cuff fades out toward the torso, where it is never seen on a real player. It is a narrow trim rather than a
# deep rib: skinning stretches the front of the sleeve on the arm's backswing and a deep band became a crescent.
underarm = smooth(.1, .5, -n[:, 0] * np.sign(p[:, 0]))
on_sleeve = (attrs['fe_sleeve'][m] > .5) if 'fe_sleeve' in attrs else np.ones(len(p), bool)
# Coverage, not a threshold: a hard cut on the edge distance stair-stepped the cuff's inner edge into a saw-tooth.
cuff_w = LOOK['cuffWidth'] * (1 - underarm)
cuff = smooth(cuff_w + .0007, cuff_w - .0007, ed) * ((lat > .1) & outer & on_sleeve) * (cuff_w > .001)
stitch = np.exp(-((ed - LOOK['stitchFrom']) / .0007) ** 2) + np.exp(-((ed - LOOK['stitchFrom'] - .005) / .0007) ** 2)
stitch = stitch * (1 - cuff) + np.exp(-((ed - LOOK['cuffWidth']) / .0008) ** 2) * (lat > .1)
# Side panels are a ventilation mesh: open cells every six texels (about 9 mm), as cut-and-sewn match shirts use.
mesh = (np.cos(np.pi * tx / 3) * np.cos(np.pi * ty / 3) + 1) / 2
pattern[m] = (1 - LOOK['sidePanelShade'] * side - .05 * seam + .015 * fbm(p, 40, 2, 61)
              + LOOK['knitTone'] * (.14 * pique * (1 - side) - .45 * mesh * side + .28 * yarn + .65 * drift))
# The renderer draws the club's crest; its backing holds the cloth flat here. The runtime's axes are Y up, Z forward.
CREST = CAT['runtime']['shirt']['crest']
shield = (smooth(1.5, 1, np.abs(p[:, 0] - CREST['centreX']) / CREST['halfWidth'])
          * smooth(1.5, 1, np.abs(p[:, 2] - CREST['centreY']) / CREST['halfHeight']) * (n[:, 1] < -.5))
accent[m] = cuff
folds = (np.exp(-((p[:, 2] - 1.0) / .09) ** 2) * fbm(np.stack([p[:, 0] * 3, p[:, 1] * 3, p[:, 2] * .4], 1), 25, 2, 62)
         + np.exp(-((p[:, 2] - 1.3) / .06) ** 2) * side * fbm(p, 30, 2, 63))
height[m] = (LOOK['knitDepth'] * (.16 * pique * (1 - side) + .35 * yarn + .75 * drift) - LOOK['meshDepth'] * .55 * mesh * side + folds * .0012 * (not (C.OUT / 'folds-normal.png').exists())
             - seam * LOOK['seamDepth'] - stitch * LOOK['stitchDepth'] + cuff * np.sin(p[:, 2] * 3000 + p[:, 1] * 900) * .00006)
# Folds die out at the taped hem and cuffs, and under the crest, whose backing holds the cloth flat.
height[m] += drape('jersey', p) * smooth(*LOOK['foldHemFade'], ed) * (1 - .8 * np.clip(shield, 0, 1))
# Match shirts are a smooth polyester knit with a soft sheen, not matte cotton; the rib cuff is duller.
rough[m] = (cuff * .75 + (1 - cuff) * (LOOK['jerseyRoughness'] + .06 * side
                                         + LOOK['knitRoughness'] * (.15 * pique + .65 * yarn + drift) + .04 * fbm(p, 25, 2, 64)))
m = region('shorts'); p = pos[m]
_sed, _ = edge_distance('FE Shorts', p, attrs['fe_edge_dist'][m] if 'fe_edge_dist' in attrs else np.ones(len(p), np.float32))
# The leg hem is a turned-up, double-stitched band; its doubled fabric reads a touch darker than the leg.
pattern[m] = 1 + .02 * fbm(p, 40, 2, 71) - .06 * (_sed < LOOK['shortsHemBand']) * (p[:, 2] < .85)
outer = np.abs(nrm[m][:, 0]) > .8
accent[m] = (outer & (np.abs(p[:, 1] - p[:, 1].mean() + .0) < .012)).astype(np.float32)
sed, _ = edge_distance('FE Shorts', p, attrs['fe_edge_dist'][m] if 'fe_edge_dist' in attrs else np.ones(len(p), np.float32))
edge_img[m] = sed
hem_stitch = np.exp(-((sed - LOOK['stitchFrom']) / .0007) ** 2) + np.exp(-((sed - LOOK['stitchFrom'] - .005) / .0007) ** 2)
# Shorts are woven, not knitted: a fine diagonal twill in texel space, so the two fabrics read differently up close.
ty, tx = np.nonzero(m)
twill = np.sin(2 * np.pi * (tx + ty) / 4)
drift = fbm(p, 140, 3, 74); drift = (drift - drift.mean()) / (drift.std() + 1e-6)
pattern[m] = pattern[m] + LOOK['knitTone'] * .22 * twill
height[m] = (LOOK['twillDepth'] * (.25 * twill + .9 * drift) - hem_stitch * .00015
             + fbm(p, 20, 2, 72) * .0008 * (not (C.OUT / 'folds-normal.png').exists()))
height[m] += drape('shorts', p) * smooth(*LOOK['foldHemFade'], sed)
# Match shorts are a lighter, shinier woven polyester than the shirt.
rough[m] = LOOK['shortsRoughness'] + .5 * LOOK['knitRoughness'] * (.25 * twill + drift) + .03 * fbm(p, 25, 2, 73)
m = region('socks'); p = pos[m]
ang = np.arctan2(p[:, 1], p[:, 0] - np.sign(p[:, 0]) * .1)
rib_sock = np.sin(ang * 84)
pattern[m] = 1 + .022 * fbm(p, 40, 2, 81) + .018 * rib_sock
accent[m] = (p[:, 2] > p[:, 2].max() - .03).astype(np.float32) * (p[:, 2] < p[:, 2].max() - .018)
height[m] = rib_sock * .00024 + drape('socks', p) * 1.45
rough[m] = .86 + .04 * rib_sock

# Long sleeve: the shirt's knit carried down the arm, so the two read as one garment at every camera.
m = region('sleeve_long'); p = pos[m]
ty, tx = np.nonzero(m)
pique = np.cos(np.pi * tx / 2) * np.cos(np.pi * ty / 2)
drift = fbm(p, 110, 3, 65); drift = (drift - drift.mean()) / (drift.std() + 1e-6)
yarn = (np.sin(tx * 12.9898 + ty * 78.233) * 43758.5453) % 1 - .5
pattern[m] = 1 + .015 * fbm(p, 40, 2, 61) + LOOK['knitTone'] * (.14 * pique + .28 * yarn + .65 * drift)
height[m] = LOOK['knitDepth'] * (.16 * pique + .35 * yarn + .75 * drift)
rough[m] = LOOK['jerseyRoughness'] + LOOK['knitRoughness'] * (.15 * pique + .65 * yarn + drift)
# A rib cuff in the club's trim at the wrist end of each arm, as on the short sleeve's hem. The arm's axis is the
# principal direction of the forearm's end on each side: the whole sleeve bends at the elbow, and its direction would
# cut the cuff askew. The wrist is its far end from the body.
SLEEVE = CAT['sleeve']
# Long enough beside the forearm's width for its direction to be clear, short of the elbow.
FOREARM_END = .16
cuff = np.zeros(len(p), np.float32)
rib = np.zeros(len(p), np.float32)
for side in (1, -1):
    on = np.sign(p[:, 0]) == side
    q = p[on] - p[on].mean(0)
    axis = np.linalg.svd(q, full_matrices=False)[2][0]
    axis = axis * np.sign(axis[0] * side)
    for _ in range(4):
        along = q @ axis
        end = q[along > along.max() - FOREARM_END]
        turned = np.linalg.svd(end - end.mean(0), full_matrices=False)[2][0]
        axis = turned * np.sign(turned @ axis)
    along = q @ axis
    radial = q - along[:, None] * axis[None, :]
    up = np.cross(axis, [0, 1, 0]); up /= np.linalg.norm(up)
    ang = np.arctan2(radial @ np.cross(axis, up), radial @ up)
    cuff[on] = smooth(SLEEVE['cuffWidth'] + .0007, SLEEVE['cuffWidth'] - .0007, along.max() - along)
    rib[on] = np.sin(ang * SLEEVE['cuffRibs']) * SLEEVE['cuffRibDepth'] * cuff[on]
height[m] += rib + drape('sleeve', p) * (1 - cuff)
accent[m] = np.maximum(accent[m], cuff)

for key in ('jersey', 'shorts', 'socks', 'sleeve_long'):
    m = region(key)
    channels[m, 0] = pattern[m] / 2
    channels[m, 1] = accent[m]
    channels[m, 2] = 0

trim_tile = (tile_img == C.ATLAS_TILES.index('trim')) & mask
boot = region('boots') & ~trim_tile
# Boot parts come from boot_geo.py's per-vertex part index. The upper's panels, stitching and heel counter are an
# original design drawn here (no maker's marks); the player's boot colours are applied per instance.
part = np.rint(attrs['fe_boot_part'][boot]) if 'fe_boot_part' in attrs else np.zeros(int(boot.sum()))
UPPER, PLATE, STUD, TONGUE, LACE, LINING, TAB = range(7)
pp = pos[boot]; nn = nrm[boot]
side = np.sign(pp[:, 0])
along = np.zeros(len(pp), np.float32)
for sx in (1, -1):
    m_side = side == sx
    y = pp[m_side, 1]
    along[m_side] = (y.max() - y) / (y.max() - y.min())
centre_x = {sx: np.median(pp[side == sx, 0]) for sx in (1, -1)}
outward = (pp[:, 0] - np.vectorize(centre_x.get)(side)) * side
z = pp[:, 2]
B_SHADE = np.ones(len(pp), np.float32); B_ACC = np.zeros(len(pp), np.float32); B_NEU = np.zeros(len(pp), np.float32)
B_R = np.full(len(pp), .4, np.float32); B_H = np.zeros(len(pp), np.float32)
BS = LOOK['bootShade']
u = part == UPPER
# Upper: a fine synthetic weave, a toe-cap seam, a firmer heel counter and a lower quarter overlay; seams carry a
# stitch row that catches light at close cameras.
weave = np.sin(pp[:, 0] * 2600 + pp[:, 1] * 2600) * np.sin(pp[:, 2] * 2600 - pp[:, 1] * 2600)
toe_seam = .68 + .05 * np.cos(outward * 60)
# The heel counter is a curved panel: wide along the sole, narrowing toward the collar.
# Its front edge sweeps in a curve from the sole up to the collar; a straight diagonal read as a sticker.
heel_seam = .1 + .16 * (1 - smooth(.012, .085, z)) ** 1.7
# The accent follows the construction (a heel-counter wrap) rather than a free stripe on the side, which could read
# as a maker's mark.
counter = along < heel_seam
# It starts right on the plate, so no strip of bare upper separates the two.
band = counter & (z > .0115)
# The lower quarter is an overlay panel running heel counter to toe cap and rising under the arch; it breaks the long
# bare side into the construction a real boot shows.
span_q = np.clip((along - heel_seam) / np.maximum(toe_seam - .05 - heel_seam, 1e-3), 0, 1)
quarter_top = .03 + .018 * np.clip(np.sin(np.pi * span_q), 0, 1) ** 1.5
quarter = ~counter & (along < toe_seam - .05) & (z < quarter_top)
toe_cap = along > toe_seam
seam_d = np.minimum(np.abs(along - toe_seam), np.abs(along - heel_seam)) * .28
# Seams are measured in metres; the quarter's top edge is a height, not a fraction of the length.
seam_d = np.minimum(seam_d, np.where(~counter & (along < toe_seam - .05), np.abs(z - quarter_top), 1.0))
stitch = (seam_d > .0016) & (seam_d < .0026) & (np.sin((pp[:, 1] + pp[:, 2]) * 2300) > .3)
# Second stitch row a few millimetres inside the first: double stitching is what makes a seam read as sewn.
stitch2 = (seam_d > .0034) & (seam_d < .0042) & (np.sin((pp[:, 1] + pp[:, 2]) * 2300 + 1.5) > .3)
upper = (1 + .08 * fbm(pp, 60, 2, 91))
upper = np.where(quarter, BS['quarter'] * (1 + .08 * fbm(pp, 60, 2, 92)), upper)
upper = np.where(toe_cap, upper * BS['toeCap'], upper)
# The counter is a shade deeper than the plate so the two accent parts read as separate pieces.
upper = np.where(band, BS['band'], upper)
# Tone-on-tone thread: white stitching read as a cheap toy at every distance.
upper = np.where(stitch | stitch2, upper * BS['stitch'], upper)
B_SHADE[u] = upper[u]; B_ACC[u] = band[u]
# Satin, with a broad highlight: below about 0.5 the toe caught a tight patent-leather glint.
B_R[u] = np.select([band, quarter, toe_cap], [.62, .36, .52], .56)[u]
# Soft flex creases across the vamp at the ball line, where every worn boot folds; a spotless vamp read as moulded.
crease = np.zeros(len(pp), np.float32)
for k, c0 in enumerate((.6, .635, .67)):
    wob = c0 + .012 * np.sin(outward * 140 + k * 2.1)
    crease += np.exp(-((along - wob) * .28 / .0035) ** 2) * (.8 + .2 * np.cos(k * 1.7))
crease *= smooth(.035, .06, z) * (1 - smooth(.035, .05, np.abs(outward)))
B_H[u] = (weave * .00002 - .00018 * (seam_d < .0012) - .00006 * (stitch | stitch2) + .00008 * band
          + .00012 * quarter - .0004 * crease)[u]
# Eyelets: punched holes ringed by a stitched reinforcement, at the points the laces leave the upper.
eyelets = np.array(json.loads((C.OUT / 'kit-report.json').read_text())['boot']['eyelets'])
d_eye = np.full(len(pp), np.inf, np.float32)
for e in eyelets:
    d_eye = np.minimum(d_eye, np.linalg.norm(pp - e, axis=1))
hole, ring = (d_eye < .0019) & u, (d_eye >= .0019) & (d_eye < .0034) & u
B_SHADE[hole] = .15; B_H[hole] -= .0004; B_R[hole] = .8
B_SHADE[ring] = BS['eyeletRing']; B_H[ring] += .00012; B_R[ring] = .25
# Eyelet facing: a raised, glossier strip along each lacing edge that carries the eyelets.
facing = u & (d_eye >= .0034) & (d_eye < .0085)
B_SHADE[facing] = BS['facing']; B_R[facing] = .32; B_H[facing] += .00009
# Neutral parts keep a fixed grey whatever the player's boot colours: knit tongue, laces, lining, pull tab, studs.
# Their shade channel is the grey's linear luminance.
NEU = LOOK['bootNeutral']
t = part == TONGUE
B_NEU[t] = 1; B_SHADE[t] = NEU['tongue'] * (1 + .1 * fbm(pp[t], 80, 2, 93))
B_R[t] = .8
# Knit: fine ribs across the tongue and a loop texture along them.
B_H[t] = np.sin(pp[t, 1] * 1400) * .00006 + np.sin(pp[t, 0] * 4200) * np.sin(pp[t, 1] * 4200) * .00003
la = part == LACE
lace = NEU['lace'] * (1 + .12 * fbm(pp[la], 200, 2, 94))
# Laces pick up dirt and shade where they dive into the eyelets and press on each other; uniform white read as plastic.
if len(eyelets):
    lace *= .55 + .45 * smooth(.0015, .006, d_eye[la])
B_NEU[la] = 1; B_SHADE[la] = lace
B_R[la] = .72
# A flat woven tape: fine ribs across it and a herringbone along it.
B_H[la] = np.sin((pp[la, 0] + pp[la, 1]) * 5000) * .00004 + np.sin((pp[la, 0] - pp[la, 2]) * 9000) * .00002
li = part == LINING
B_NEU[li] = 1; B_SHADE[li] = NEU['lining']; B_R[li] = .9; B_H[li] = fbm(pp[li], 300, 2, 95) * .00004
pl = part == PLATE
B_ACC[pl] = 1; B_SHADE[pl] = 1 + .04 * fbm(pp[pl], 50, 2, 96)
B_R[pl] = .35
# Ribs across the plate's underside where the forefoot flexes; the edge stays smooth.
B_H[pl] = np.where(nn[pl, 2] < -.7, np.sin(along[pl] * 220) * .00008, 0)
tb = part == TAB
# Woven webbing: lighter than the lining so the loop reads against the dark counter and the sock.
B_NEU[tb] = 1; B_SHADE[tb] = NEU['tab'] * (1 + .06 * fbm(pp[tb], 200, 2, 97))
B_R[tb] = .75; B_H[tb] = np.sin(pp[tb, 2] * 6000) * .00003
st = part == STUD
B_NEU[st] = 1; B_SHADE[st] = NEU['stud']; B_R[st] = .45
B_H[st] = 0
channels[boot, 0] = np.clip(B_SHADE, 0, 2) / 2
channels[boot, 1] = B_ACC
channels[boot, 2] = B_NEU
rough[boot] = B_R; height[boot] = B_H
# The trim tile is shared by collar, cuffs, sock tops and boot soles: a finely ribbed knit in the kit's trim colour,
# slightly shaded below pure 1.0 so white crew-neck collars keep crisp rib relief instead of blowing out like paper.
pt = pos[trim_tile]
trim_az = np.arctan2(pt[:, 0], -(pt[:, 1] - LOOK['torsoAxisY']))
collar_rib = np.sin(trim_az * 160.0)
channels[trim_tile, 0] = (0.94 + .025 * fbm(pt, 60, 2, 101) + .022 * collar_rib) / 2
channels[trim_tile, 1] = 1
channels[trim_tile, 2] = region('boots')[trim_tile]
height[trim_tile] = collar_rib * .00014 + np.sin(pt[:, 0] * 1800 + pt[:, 1] * 1800) * .00003
rough[trim_tile] = .84 + .04 * collar_rib

# ---------------------------------------------------------------- dilation and normal derivation
def dilate(arrays, valid, passes):
    """Grows `arrays` out of the valid texels, one ring a pass, each new texel the mean of its valid neighbours."""
    valid = valid.copy()
    for _ in range(passes):
        wide = valid | np.roll(valid, 1, 0) | np.roll(valid, -1, 0)
        y, x = np.nonzero((wide | np.roll(wide, 1, 1) | np.roll(wide, -1, 1)) & ~valid)
        if not len(y):
            break
        count = np.zeros(len(y), np.float32)
        total = [np.zeros((len(y),) + a.shape[2:], np.float32) for a in arrays]
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            ny, nx = (y - dy) % valid.shape[0], (x - dx) % valid.shape[1]
            there = valid[ny, nx]
            count += there
            for t, a in zip(total, arrays):
                t += a[ny, nx] * (there[:, None] if a.ndim == 3 else there)
        for t, a in zip(total, arrays):
            a[y, x] = t / (count[:, None] if a.ndim == 3 else count)
        valid[y, x] = True
    return valid


def slope(h, axis):
    dh = (np.roll(h, -1, axis) - np.roll(h, 1, axis))
    dp = np.linalg.norm(np.roll(pos, -1, axis) - np.roll(pos, 1, axis), axis=-1)
    ok = mask & np.roll(mask, -1, axis) & np.roll(mask, 1, axis) & (dp > 1e-7)
    return np.where(ok, dh / np.maximum(dp, 1e-7), 0)


su, sv = slope(height, 1), slope(height, 0)
normal = np.stack([-su, -sv, np.ones_like(su)], -1)
normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
# At an island's edge the slope has no neighbour to read, and calling it flat drew every seam across a muscle as a line.
# The last two texels of the skin take the slope beside them instead.
skin = region('skin')
inner = skin.copy()
for _ in range(2):
    inner &= np.roll(inner, 1, 0) & np.roll(inner, -1, 0) & np.roll(inner, 1, 1) & np.roll(inner, -1, 1)
carried = normal.copy()
reached = dilate([carried], inner, 4) & skin
normal[reached] = carried[reached]
normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
# Cloth folds come from the baked drape (bake_folds.py), blended under the knit detail with whiteout blending.
fold_path = C.OUT / 'folds-normal.png'
fold_report = {'texels': 0}
if fold_path.exists():
    raw = Image.open(fold_path).convert('RGBA')
    F = np.asarray(raw, np.float32) / 255
    # The bake covers the atlas top half, where the jersey and shorts tiles live; the rest carries no fold.
    flat = np.zeros((H - F.shape[0], SIZE, 4), np.float32); flat[..., :3] = (.5, .5, 1)
    F = np.concatenate([F, flat], 0)
    # The solver's per-vertex jitter bakes as speckle that reads as stains; only folds wider than the blur survive.
    # Normalised convolution: texels outside the baked islands carry no fold, and averaging them in left
    # rectangular light blocks along every UV seam.
    valid = (F[..., 3] > .5).astype(np.float32)
    def blur(a):
        sigma = LOOK['foldBlurPx']; r = int(3 * sigma)
        k = np.exp(-.5 * (np.arange(-r, r + 1) / sigma) ** 2); k /= k.sum()
        for axis in (0, 1):
            pad = np.pad(a, [(r, r) if i == axis else (0, 0) for i in range(2)], mode='edge')
            n = a.shape[axis]
            a = sum(w * (pad[i:i + n] if axis == 0 else pad[:, i:i + n]) for i, w in enumerate(k))
        return a.astype(np.float32)
    weight = blur(valid)
    soft = np.stack([blur((F[..., c] * 2 - 1) * valid) for c in range(3)], -1) / np.maximum(weight, 1e-4)[..., None]
    fold = np.where(valid[..., None] > 0, soft, F[..., :3] * 2 - 1)
    # Blender bakes +Y along its V (up); the atlas convention is +Y along glTF V (image rows downward).
    fold[..., 1] *= -1
    # Taped hems and cuffs are stiff: the folds fade out toward an opening instead of pinching the edge.
    # The bake is in tangent space and the runtime basis differs from Blender's across a UV seam, which left hard
    # light steps along island borders; the folds fade to zero toward every border so the two sides meet flat.
    inset = valid.copy(); ramp = np.zeros_like(valid)
    for _ in range(LOOK['foldSeamFadePx']):
        ramp += inset
        inset = inset * np.roll(inset, 1, 0) * np.roll(inset, -1, 0) * np.roll(inset, 1, 1) * np.roll(inset, -1, 1)
    seam_fade = ramp / LOOK['foldSeamFadePx']
    strength = (LOOK['foldStrength'] * smooth(LOOK['foldHemFade'][0], LOOK['foldHemFade'][1], edge_img)
                * seam_fade)
    # Under the arm the drape is crushed and the shirt is laid smooth after it: what the bake reads there is the crush,
    # and wherever a fold leans over this far the ray met another layer of cloth.
    pit = np.array(LOOK['foldPit'])
    under_arm = np.linalg.norm(np.stack([np.abs(pos[..., 0]), pos[..., 1], pos[..., 2]], -1) - pit, axis=-1)
    strength = strength * np.where(region('jersey'), smooth(*LOOK['foldPitFade'], under_arm), 1)
    strength = strength * smooth(*LOOK['foldTrusted'], fold[..., 2] / (np.linalg.norm(fold, axis=-1) + 1e-8))
    # The high-resolution drape still records the nipples as points; a shirt stretched over the pec carries no
    # fold there, so the bake fades out around each one.
    if 'fe_nipple' in attrs:
        jm = region('jersey')
        hot = jm & (attrs['fe_nipple'] > .5)
        for sx in (1, -1):
            side_hot = hot & (pos[..., 0] * sx > 0)
            if side_hot.any():
                c = pos[side_hot].mean(0)
                d = np.linalg.norm(pos - c, axis=-1)
                strength = strength * np.where(jm, smooth(LOOK['foldNippleFade'] * .4, LOOK['foldNippleFade'], d), 1)
                fold_report.setdefault('nipples', []).append([round(float(v), 4) for v in c])
    fold[..., 0] *= strength; fold[..., 1] *= strength
    # The drape pinches a few vertices along the hem into spikes no cloth holds; past this slope a fold only leans over.
    steep = np.hypot(fold[..., 0], fold[..., 1]) / LOOK['foldSteepest']
    held = np.where(steep > 1e-4, np.tanh(steep) / np.maximum(steep, 1e-4), 1)
    fold[..., 0] *= held; fold[..., 1] *= held
    fold /= np.linalg.norm(fold, axis=-1, keepdims=True) + 1e-8
    textile = (region('jersey') | region('shorts')) & (F[..., 3] > .5) & (fold[..., 2] > .3)
    blended = np.stack([fold[..., 0] + normal[..., 0], fold[..., 1] + normal[..., 1], fold[..., 2] * normal[..., 2]], -1)
    blended /= np.linalg.norm(blended, axis=-1, keepdims=True)
    normal = np.where(textile[..., None], blended, normal)
    fold_report['texels'] = int(textile.sum())




def encode(chan, nmap, r, valid):
    chan, nmap, r = chan.copy(), nmap.copy(), r.copy()
    dilate([chan, nmap, r], valid, 16)
    rgb = np.clip(chan[..., :3], 0, 1)
    srgb = np.where(rgb <= .0031308, rgb * 12.92, 1.055 * rgb ** (1 / 2.4) - .055)
    a = np.concatenate([srgb, np.clip(chan[..., 3:], 0, 1)], -1)
    nm = nmap / np.linalg.norm(nmap, axis=-1, keepdims=True)
    d = np.concatenate([nm * .5 + .5, r[..., None]], -1)
    return (np.clip(a * 255 + .5, 0, 255).astype(np.uint8), np.clip(d * 255 + .5, 0, 255).astype(np.uint8))


# Every lock shares its cut's strips, so a strip has no one place on the head: its relief is measured on the strip itself.
for box, relief in lock_boxes:
    across = np.gradient(relief, axis=1) * .55
    along = np.gradient(relief, axis=0) * .12
    lean = np.stack([-across, -along, np.ones_like(across)], -1)
    normal[box] = lean / np.linalg.norm(lean, axis=-1, keepdims=True)
    mask[box] = True

A, D = encode(channels, normal, rough, mask)

# ---------------------------------------------------------------- numerals
# Shirt numbers are glyphs from Barlow Condensed ExtraBold (SIL Open Font License, shipped with the client), one digit
# per cell. Each glyph is centred in its cell with the cell's margin around it, so mips never bleed one digit into the
# next. The renderer projects them onto the back and chest; the outline channel lets it border them in the trim colour.
NUM = LOOK['numerals']
font_path = Path(__file__).resolve().parents[3] / 'FootballEngine.Client' / 'Assets' / 'Fonts' / NUM['font']
tile = C.ATLAS_TILES.index('numerals')
cols, rows = NUM['columns'], NUM['rows']
cell_w, cell_h = T // cols, T // rows
assert cols * rows >= 10, "the numeral grid needs a cell per digit"
glyph = Image.new('L', (T, T), 0)
draw = ImageDraw.Draw(glyph)
font = ImageFont.truetype(str(font_path), 64)
# Size from the digits' common cap height, so every number has the same height on the shirt.
top, bottom = min(font.getbbox(d)[1] for d in '0123456789'), max(font.getbbox(d)[3] for d in '0123456789')
font = ImageFont.truetype(str(font_path), int(64 * NUM['glyphHeight'] * cell_h / (bottom - top)))
widest = 0
for k, digit in enumerate('0123456789'):
    cx, cy = (k % cols + .5) * cell_w, (k // cols + .5) * cell_h
    x0, y0, x1, y1 = font.getbbox(digit)
    widest = max(widest, x1 - x0)
    draw.text((cx - (x0 + x1) / 2, cy - (y0 + y1) / 2), digit, font=font, fill=255)
outline = glyph.filter(ImageFilter.MaxFilter(2 * NUM['outlinePx'] + 1))
tx0, ty0 = (tile % 4) * T, (tile // 4) * T
A[ty0:ty0 + T, tx0:tx0 + T] = 0
A[ty0:ty0 + T, tx0:tx0 + T, 1] = np.asarray(outline)
A[ty0:ty0 + T, tx0:tx0 + T, 3] = np.asarray(glyph)
D[ty0:ty0 + T, tx0:tx0 + T] = (128, 128, 255, 200)
if widest + 2 * NUM['outlinePx'] > cell_w:
    raise SystemExit(f'numeral glyphs ({widest} px plus outline) overflow their {cell_w} px cells')

Image.fromarray(A, 'RGBA').save(C.OUT / 'player-albedo.png')
Image.fromarray(D, 'RGBA').save(C.OUT / 'player-normal-roughness.png')
coverage = {k: float((obj == i).sum()) / (T * T) for i, k in enumerate(OBJS)}
numerals = {'tile': tile, 'columns': cols, 'rows': rows, 'digits': '0123456789',
            'glyphWidth': round(widest / cell_w, 4), 'glyphHeight': NUM['glyphHeight'],
            'font': NUM['font'], 'licence': 'SIL Open Font License 1.1'}
(C.OUT / 'atlas-report.json').write_text(json.dumps({'tileCoverage': coverage, 'folds': fold_report,
                                                     'numerals': numerals, 'seconds': time.time() - started}, indent=2))
print('ATLAS_PAINTED', json.dumps(coverage), f'{time.time() - started:.1f}s', flush=True)
