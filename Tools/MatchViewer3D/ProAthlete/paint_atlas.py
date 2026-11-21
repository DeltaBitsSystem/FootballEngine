"""Step 3b: paint the athlete atlas from 3D surface samples; every pixel is generated here.

python3 Tools/MatchViewer3D/ProAthlete/paint_atlas.py
Reads Pro-Athlete/surface-sample.npz, writes player-albedo.png and player-normal-roughness.png (4096 RGBA).
Normals are tangent-space in the runtime's glTF UV frame: +X along +U, +Y along +V (image rows downward).
"""
import importlib.util, json, sys, time
from pathlib import Path
import numpy as np
from PIL import Image

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('pa_common', Path(__file__).with_name('common.py'))
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
LOOK = json.loads(C.PARAMS_PATH.read_text())['look']
SIZE = 4096
H = SIZE // 2
T = SIZE // 4
S = np.load(C.OUT / 'surface-sample.npz')
L = {k: np.array(v) for k, v in json.loads(str(S['landmarks'])).items()}
started = time.time()

# ---------------------------------------------------------------- rasterisation
pos = np.zeros((H, SIZE, 3), np.float32)
nrm = np.zeros((H, SIZE, 3), np.float32)
obj = np.full((H, SIZE), -1, np.int8)
attrs = {}
OBJS = ['skin', 'eyes', 'hair', 'jersey', 'shorts', 'socks', 'boots']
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


albedo = np.zeros((H, SIZE, 3), np.float32)
height = np.zeros((H, SIZE), np.float32)
rough = np.full((H, SIZE), .8, np.float32)
# Albedo alpha is coverage; only hair reads it (the renderer turns it into MSAA samples), everything else is solid.
cover = np.ones((H, SIZE), np.float32)


def region(i):
    return obj == i


# ---------------------------------------------------------------- skin
m = region(0); p = pos[m]; n = nrm[m]
tone = srgb_to_linear(LOOK['skinTone'])
skin = np.tile(tone, (len(p), 1))
skin *= (1 + .045 * fbm(p, 9, 3, 1))[:, None]
skin[:, 0] *= 1 + .02 * fbm(p, 22, 2, 2)
# MakeHuman's eye joint sits behind the globe; the visible eyeball centre is measured on the eye mesh itself.
EP = S['eyes_pos'].reshape(-1, 3)
eyeL, eyeR = EP[EP[:, 0] > 0].mean(0), EP[EP[:, 0] < 0].mean(0)
EYE_R = float(np.linalg.norm(EP[EP[:, 0] > 0] - eyeL, axis=1).mean())
mouth_z = (L['joint-l-lowerlid'][2] + L['joint-jaw'][2]) / 2
lips_w = attrs['fe_lips'][m]
lip_pts = p[lips_w > .5]
lip_c = lip_pts.mean(0) if len(lip_pts) else np.array([0, -.16, mouth_z])
front = p[:, 1] < eyeL[1] + .02
red = np.zeros(len(p), np.float32)
for sx in (1, -1):
    cheek = np.array([sx * (abs(eyeL[0]) + .012), eyeL[1] - .012, eyeL[2] - .032])
    red += .55 * gauss(p, cheek, .014)
red += .45 * gauss(p, np.array([0, lip_c[1] - .012, eyeL[2] - .028]), .009)
red += .5 * attrs['fe_ears'][m]
red = np.clip(red, 0, 1)
skin = skin * (1 - .16 * red[:, None]) + srgb_to_linear((190, 105, 95)) * (.16 * red[:, None])
# Clean-shaven athlete: a cool stubble shadow over jaw, chin and upper lip, broken up by follicle noise.
dx = np.abs(p[:, 0])
jaw = L['joint-jaw']
beard = smooth(lip_c[2] + .016, lip_c[2] + .004, p[:, 2]) * smooth(jaw[2] - .045, jaw[2] - .01, p[:, 2])
beard *= front * smooth(.075, .05, dx)
upper_lip = gauss(p, np.array([0, lip_c[1], lip_c[2] + .011]), .008) * (dx < .022)
beard = np.clip(beard + upper_lip * .8, 0, 1) * (1 - smooth(.3, .6, lips_w))
follicle = smooth(.15, .6, vnoise(p, 2600, 5))
skin = skin * (1 - (LOOK['stubble'] * beard * (.55 + .45 * follicle))[:, None]) + srgb_to_linear((70, 60, 55)) * (LOOK['stubble'] * .35 * beard)[:, None]
lip_col = srgb_to_linear(LOOK['lipTone'])
lw = (.8 * smooth(.4, .95, lips_w))[:, None]
skin = skin * (1 - lw) + lip_col * (1 + .05 * fbm(p, 120, 2, 7))[:, None] * lw
# Eyebrows are analytic in head space: thick medial head, arched body, tapering lateral tail.
brow = np.zeros(len(p), np.float32)
for eye, sx in ((eyeL, 1), (eyeR, -1)):
    d = (p[:, 0] * sx) - abs(eye[0])
    h = p[:, 2] - eye[2]
    s = np.clip((d + .022) / .052, 0, 1)
    centre = LOOK['browHeight'] + .004 * np.sin(np.pi * np.clip(s * 1.15, 0, 1)) - .002 * s
    half = .0052 * (1 - s) + .0022 * s
    band = smooth(half, half * .45, np.abs(h - centre)) * smooth(-.024, -.019, d) * smooth(.032, .025, d)
    hairs = smooth(-.1, .5, vnoise(np.stack([d * 1.0, h * 4.0, p[:, 1]], 1), 1400, 11 + (sx > 0)))
    brow = np.maximum(brow, band * (.55 + .45 * hairs) * (n[:, 1] < -.25))
hair_col = srgb_to_linear(LOOK['hairTone'])
skin = skin * (1 - .92 * brow[:, None]) + hair_col * .8 * (.92 * brow[:, None])
# Lash line: skin that wraps the eyeball, darkest along the upper lid.
lash = np.zeros(len(p), np.float32)
for eye in (eyeL, eyeR):
    r = np.linalg.norm(p - eye, axis=1)
    lash = np.maximum(lash, smooth(EYE_R + .0028, EYE_R + .0003, r) * (.35 + .65 * smooth(eye[2] - .002, eye[2] + .003, p[:, 2])))
skin = skin * (1 - .75 * lash[:, None]) + srgb_to_linear((30, 22, 20)) * (.75 * lash[:, None])
# Scalp under a short cut reads as a darker fade, following the same hairline curve as the hair shell.
HL = json.loads((C.OUT / 'kit-report.json').read_text())['hairline']
az = np.degrees(np.abs(np.arctan2(p[:, 0], -(p[:, 1] - HL['centreY']))))
line = HL['top'] - np.interp(az, HL['azimuthDeg'], HL['drop'])
below = np.interp(az, [0, 35, 60], [LOOK['fadeBelowHairlineFront'], LOOK['fadeBelowHairlineFront'], LOOK['fadeBelowHairline']])
scalp = smooth(line - below, line + .002, p[:, 2]) * (1 - smooth(.2, .6, attrs['fe_ears'][m]))
scalp *= .55 + .45 * smooth(-.3, .5, vnoise(p, 2200, 14))
skin = skin * (1 - .62 * scalp[:, None]) + hair_col * (.62 * scalp[:, None]) * (1 + .3 * vnoise(p, 2000, 13))[:, None]
nails = smooth(.3, .8, attrs['fe_nails'][m])
skin = skin * (1 - nails[:, None]) + srgb_to_linear((222, 190, 178)) * nails[:, None]
albedo[m] = skin
tzone = gauss(p, np.array([0, eyeL[1] - .02, eyeL[2] + .03]), .025) + gauss(p, np.array([0, lip_c[1] - .015, eyeL[2] - .025]), .01)
rough[m] = np.clip(.55 - .1 * np.clip(tzone, 0, 1) - .14 * lw[:, 0] - .25 * nails + .05 * beard + .03 * fbm(p, 60, 2, 21), .3, .75)
pores = vnoise(p, 1700, 31) * .00006 * (1 - lw[:, 0]) * (1 - nails) + vnoise(p, 420, 32) * .00005
forehead = smooth(eyeL[2] + .028, eyeL[2] + .04, p[:, 2]) * smooth(eyeL[2] + .075, eyeL[2] + .06, p[:, 2]) * front
pores += forehead * np.sin(p[:, 2] * 1400 + 2 * vnoise(p, 80, 33)) * .00004
height[m] = pores

# ---------------------------------------------------------------- eyes
m = region(1); p = pos[m]
eye_c = np.where((p[:, 0] > 0)[:, None], eyeL, eyeR)
d = p - eye_c; d /= np.maximum(np.linalg.norm(d, axis=1, keepdims=True), 1e-8)
ang = np.arccos(np.clip(-d[:, 1], -1, 1))
theta = np.arctan2(d[:, 2], d[:, 0])
iris_r, pupil_r = .48, .17
sclera = srgb_to_linear((222, 214, 204)) * (1 - .06 * smooth(.9, 1.6, ang))[:, None] + srgb_to_linear((200, 120, 110)) * (.05 * smooth(.9, 1.5, ang))[:, None]
fibres = .7 + .3 * np.sin(theta * 60 + 3 * vnoise(p, 500, 41)) * (.5 + .5 * vnoise(p, 900, 42))
iris_col = srgb_to_linear(LOOK['irisTone']) * fibres[:, None] * (1 + .5 * smooth(iris_r * .6, pupil_r, ang))[:, None]
limbal = smooth(iris_r * .82, iris_r, ang)[:, None]
iris_col = iris_col * (1 - .6 * limbal)
iris = smooth(iris_r + .03, iris_r - .01, ang)[:, None]
pupil = smooth(pupil_r + .02, pupil_r - .01, ang)[:, None]
eye = sclera * (1 - iris) + iris_col * iris
eye = eye * (1 - pupil) + srgb_to_linear((8, 7, 7)) * pupil
albedo[m] = eye
rough[m] = .12

# ---------------------------------------------------------------- hair
m = region(2); p = pos[m]; n = nrm[m]
fade = attrs['fe_hair_fade'][m]
top = smooth(.35, .8, n[:, 2])
# Strands follow front-to-back over the crown and downward over the sides.
along_top = np.stack([p[:, 0] * 1, p[:, 1] * .08, p[:, 2] * 1], 1)
along_side = np.stack([p[:, 0] * 1, p[:, 1] * 1, p[:, 2] * .1], 1)
strands = top * vnoise(along_top, 2400, 51) + (1 - top) * vnoise(along_side, 2400, 52)
clumps = fbm(p, 90, 3, 53)
hc = hair_col * (1 + .55 * strands + .3 * clumps)[:, None]
edge = smooth(.0, .65, fade)
stub = tone * (1 - .62) + hair_col * .62
shell = attrs['fe_hair_shell'][m] if 'fe_hair_shell' in attrs else np.zeros(len(p), np.float32)
# Individual strands: an anisotropic field four times finer than the colour strands, stretched along the growth.
fine = top * vnoise(along_top, 5200, 54) + (1 - top) * vnoise(along_side, 5200, 55)
tips = smooth(.0, 1.0, shell)
albedo[m] = (stub * (1 - edge[:, None]) + hc * edge[:, None]) * (1 + .35 * tips)[:, None]
# Hair is a matte fibre mass at match distance; low roughness made the shell read as a helmet.
rough[m] = .78 - .06 * edge
height[m] = (strands * .00012 + clumps * .00015) * edge
# The base layer is solid inside and breaks into strands across the hairline, revealing the painted scalp fade;
# each outer shell keeps fewer, thinner strands, so the silhouette thins out the way short hair does.
base_cover = smooth(.05, .45, fade + .35 * fine - .1)
strand_cover = smooth(.0, .18, fine - (.5 * shell - .2) + .2 * clumps) * smooth(.2, .7, fade)
cover[m] = np.where(shell > 0, strand_cover, base_cover)

# ---------------------------------------------------------------- textiles (pattern, colour applied per kit)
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


pattern = np.ones((H, SIZE), np.float32)
accent = np.zeros((H, SIZE), np.float32)
m = region(3); p = pos[m]; n = nrm[m]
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
flank = (1 - smooth(LOOK['panelTop'] - .04, LOOK['panelTop'], p[:, 2])) * (1 - smooth(LOOK['panelMaxX'] - .025, LOOK['panelMaxX'], np.abs(p[:, 0])))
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
              + LOOK['knitTone'] * (.5 * pique * (1 - side) - mesh * side + .3 * yarn + .3 * drift))
# Original crest: a small rounded shield on the wearer's left chest, embroidered in the trim colour.
crest_c = np.array([.085, -.13, 1.36]); q = p - crest_c
# Coverage, not a hard test, so the embroidery edge is antialiased instead of stair-stepped at atlas resolution.
inside = lambda a, b: smooth(-.0006, .0006, b - a)
shield = (inside(np.abs(q[:, 0]), .028 * (1 - smooth(-.01, -.03, q[:, 2]) * .55)) * inside(np.abs(q[:, 2]), .033)
          * (n[:, 1] < -.5))
hole = inside(np.abs(q[:, 0]), .021 * (1 - smooth(-.006, -.026, q[:, 2]) * .55)) * inside(np.abs(q[:, 2]), .026)
emblem = np.maximum(shield * (1 - hole), inside(np.hypot(q[:, 0], q[:, 2] - .003), .009) * shield)
accent[m] = np.maximum(emblem, cuff)
folds = (np.exp(-((p[:, 2] - 1.0) / .09) ** 2) * fbm(np.stack([p[:, 0] * 3, p[:, 1] * 3, p[:, 2] * .4], 1), 25, 2, 62)
         + np.exp(-((p[:, 2] - 1.3) / .06) ** 2) * side * fbm(p, 30, 2, 63))
height[m] = (LOOK['knitDepth'] * (pique * (1 - side) + .4 * yarn + .5 * drift) - LOOK['meshDepth'] * mesh * side + folds * .0012 * (not (C.OUT / 'folds-normal.png').exists()) + emblem * .00025
             - seam * LOOK['seamDepth'] - stitch * LOOK['stitchDepth'] + cuff * np.sin(p[:, 2] * 3000 + p[:, 1] * 900) * .00006)
# Match shirts are a smooth polyester knit with a soft sheen, not matte cotton; the rib cuff is duller.
rough[m] = (cuff * .75 + (1 - cuff) * (LOOK['jerseyRoughness'] + .06 * side
                                         + LOOK['knitRoughness'] * (.5 * pique + yarn + drift) + .04 * fbm(p, 25, 2, 64)))
m = region(4); p = pos[m]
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
pattern[m] = pattern[m] + LOOK['knitTone'] * .6 * twill
height[m] = (LOOK['twillDepth'] * (twill + .8 * drift) - hem_stitch * .00015
             + fbm(p, 20, 2, 72) * .0008 * (not (C.OUT / 'folds-normal.png').exists()))
# Match shorts are a lighter, shinier woven polyester than the shirt.
rough[m] = LOOK['shortsRoughness'] + .5 * LOOK['knitRoughness'] * (twill + drift) + .03 * fbm(p, 25, 2, 73)
m = region(5); p = pos[m]
ang = np.arctan2(p[:, 1], p[:, 0] - np.sign(p[:, 0]) * .1)
pattern[m] = 1 + .015 * fbm(p, 40, 2, 81)
accent[m] = (p[:, 2] > p[:, 2].max() - .03).astype(np.float32) * (p[:, 2] < p[:, 2].max() - .018)
height[m] = np.sin(ang * 90) * .00012
rough[m] = .85
tile_x = np.arange(SIZE)[None, :] // T
tile_y = np.arange(H)[:, None] // T
trim_tile = (tile_x == 2) & (tile_y == 1) & mask
boot = region(6) & ~trim_tile
# Boot parts come from boot_geo.py's per-vertex part index; every part gets its own material, and the upper's panels,
# stitching and side band are an original design drawn here (no maker's marks).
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
B_ALB = np.zeros((len(pp), 3), np.float32); B_R = np.full(len(pp), .4, np.float32); B_H = np.zeros(len(pp), np.float32)
tone, accent_c = srgb_to_linear(LOOK['bootTone']), srgb_to_linear(LOOK['bootAccent'])
u = part == UPPER
# Upper: a fine synthetic weave, a toe-cap seam, a firmer heel counter and a band sweeping from the heel collar to the
# midfoot on the outside of each boot; seams carry a stitch row that catches light at close cameras.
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
upper_alb = np.tile(tone, (len(pp), 1)) * (1 + .08 * fbm(pp, 60, 2, 91))[:, None]
upper_alb = np.where(quarter[:, None], srgb_to_linear(LOOK['quarterTone']) * (1 + .08 * fbm(pp, 60, 2, 92))[:, None], upper_alb)
upper_alb = np.where(toe_cap[:, None], upper_alb * .85, upper_alb)
# The counter is a shade deeper than the plate so the two yellows read as separate parts.
upper_alb = np.where(band[:, None], accent_c * .72, upper_alb)
# Tone-on-tone thread: white stitching read as a cheap toy at every distance.
upper_alb = np.where(stitch[:, None], upper_alb * 2.2, upper_alb)
B_ALB[u] = upper_alb[u]
# Satin synthetic, not patent: the references' uppers hold a broad soft highlight.
# Satin, with a broad highlight: below about 0.5 the toe caught a tight patent-leather glint.
B_R[u] = np.select([band, quarter, toe_cap], [.62, .36, .52], .56)[u]
# Second stitch row a few millimetres inside the first: double stitching is what makes a seam read as sewn.
stitch2 = (seam_d > .0034) & (seam_d < .0042) & (np.sin((pp[:, 1] + pp[:, 2]) * 2300 + 1.5) > .3)
B_ALB[u & stitch2] = upper_alb[u & stitch2] * 2.2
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
if len(eyelets):
    d_eye = np.full(len(pp), np.inf, np.float32)
    for e in eyelets:
        d_eye = np.minimum(d_eye, np.linalg.norm(pp - e, axis=1))
    hole, ring = (d_eye < .0019) & u, (d_eye >= .0019) & (d_eye < .0034) & u
    B_ALB[hole] = tone * .15; B_H[hole] -= .0004; B_R[hole] = .8
    B_ALB[ring] = tone * 1.6; B_H[ring] += .00012; B_R[ring] = .25
    # Eyelet facing: a raised, glossier strip along each lacing edge that carries the eyelets.
    facing = u & (d_eye >= .0034) & (d_eye < .0085)
    B_ALB[facing] = tone * 1.35; B_R[facing] = .32; B_H[facing] += .00009
t = part == TONGUE
B_ALB[t] = srgb_to_linear(LOOK['tongueTone']) * (1 + .1 * fbm(pp[t], 80, 2, 93))[:, None]
B_R[t] = .8
# Knit: fine ribs across the tongue and a loop texture along them.
B_H[t] = np.sin(pp[t, 1] * 1400) * .00006 + np.sin(pp[t, 0] * 4200) * np.sin(pp[t, 1] * 4200) * .00003
la = part == LACE
lace_c = srgb_to_linear(LOOK['laceTone']) * (1 + .12 * fbm(pp[la], 200, 2, 94))[:, None]
# Laces pick up dirt and shade where they dive into the eyelets and press on each other; uniform white read as plastic.
if len(eyelets):
    lace_c *= (.55 + .45 * smooth(.0015, .006, d_eye[la]))[:, None]
B_ALB[la] = lace_c
B_R[la] = .72
# A flat woven tape: fine ribs across it and a herringbone along it.
B_H[la] = np.sin((pp[la, 0] + pp[la, 1]) * 5000) * .00004 + np.sin((pp[la, 0] - pp[la, 2]) * 9000) * .00002
li = part == LINING
B_ALB[li] = tone * .6; B_R[li] = .9; B_H[li] = fbm(pp[li], 300, 2, 95) * .00004
pl = part == PLATE
plate_c = srgb_to_linear(LOOK['plateTone'])
B_ALB[pl] = plate_c * (1 + .04 * fbm(pp[pl], 50, 2, 96))[:, None]
B_R[pl] = .35
# Ribs across the plate's underside where the forefoot flexes; the edge stays smooth.
B_H[pl] = np.where(nn[pl, 2] < -.7, np.sin(along[pl] * 220) * .00008, 0)
tb = part == TAB
# Woven webbing: lighter than the lining so the loop reads against the dark counter and the sock.
B_ALB[tb] = srgb_to_linear(LOOK['tabTone']) * (1 + .06 * fbm(pp[tb], 200, 2, 97))[:, None]
B_R[tb] = .75; B_H[tb] = np.sin(pp[tb, 2] * 6000) * .00003
st = part == STUD
B_ALB[st] = srgb_to_linear(LOOK['studTone']); B_R[st] = .45
B_H[st] = 0
albedo[boot] = B_ALB; rough[boot] = B_R; height[boot] = B_H
# Trim tile is shared by collar, cuffs, sock tops and soles: white knit, its own roughness.
pt = pos[trim_tile]
albedo[trim_tile] = srgb_to_linear(LOOK['trimTone']) * (1 + .03 * fbm(pt, 60, 2, 101))[:, None]
height[trim_tile] = np.sin(pt[:, 0] * 1800 + pt[:, 1] * 1800) * .00004
rough[trim_tile] = .85

# ---------------------------------------------------------------- dilation and normal derivation
def dilate(arrays, valid, passes):
    valid = valid.copy()
    for _ in range(passes):
        grow = np.zeros_like(valid)
        acc = [np.zeros_like(a) for a in arrays]; cnt = np.zeros(valid.shape, np.float32)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            sv = np.roll(np.roll(valid, dy, 0), dx, 1)
            for a, s in zip(acc, arrays):
                a += np.where((sv & ~valid)[..., None] if s.ndim == 3 else (sv & ~valid), np.roll(np.roll(s, dy, 0), dx, 1), 0)
            cnt += sv & ~valid
        new = cnt > 0
        for a, s in zip(acc, arrays):
            s[new] = (a[new] / (cnt[new][:, None] if s.ndim == 3 else cnt[new]))
        valid |= new
    return valid


def slope(h, axis):
    dh = (np.roll(h, -1, axis) - np.roll(h, 1, axis))
    dp = np.linalg.norm(np.roll(pos, -1, axis) - np.roll(pos, 1, axis), axis=-1)
    ok = mask & np.roll(mask, -1, axis) & np.roll(mask, 1, axis) & (dp > 1e-7)
    return np.where(ok, dh / np.maximum(dp, 1e-7), 0)


su, sv = slope(height, 1), slope(height, 0)
normal = np.stack([-su, -sv, np.ones_like(su)], -1)
normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
# Cloth folds come from the baked drape (bake_folds.py), blended under the knit detail with whiteout blending.
fold_path = C.OUT / 'folds-normal.png'
fold_report = {'texels': 0}
if fold_path.exists():
    raw = Image.open(fold_path).convert('RGBA')
    F = np.asarray(raw, np.float32) / 255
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
    # The high-resolution drape still records the nipples as points; a shirt stretched over the pec carries no
    # fold there, so the bake fades out around each one.
    if 'fe_nipple' in attrs:
        jm = region(3)
        hot = jm & (attrs['fe_nipple'] > .5)
        for sx in (1, -1):
            side_hot = hot & (pos[..., 0] * sx > 0)
            if side_hot.any():
                c = pos[side_hot].mean(0)
                d = np.linalg.norm(pos - c, axis=-1)
                strength = strength * np.where(jm, smooth(LOOK['foldNippleFade'] * .4, LOOK['foldNippleFade'], d), 1)
                fold_report.setdefault('nipples', []).append([round(float(v), 4) for v in c])
    fold[..., 0] *= strength; fold[..., 1] *= strength
    fold /= np.linalg.norm(fold, axis=-1, keepdims=True) + 1e-8
    textile = (region(3) | region(4)) & (F[..., 3] > .5) & (fold[..., 2] > .3)
    blended = np.stack([fold[..., 0] + normal[..., 0], fold[..., 1] + normal[..., 1], fold[..., 2] * normal[..., 2]], -1)
    blended /= np.linalg.norm(blended, axis=-1, keepdims=True)
    normal = np.where(textile[..., None], blended, normal)
    fold_report['texels'] = int(textile.sum())


def kit_layer(palette):
    """Compose home or away colours: textile tiles take kit colour, trim stays trim, skin/hair/eyes/boots are shared."""
    out = albedo.copy()
    for i, key in ((3, 'jersey'), (4, 'shorts'), (5, 'socks')):
        m = region(i) & ~trim_tile
        base = srgb_to_linear(palette[key]) * pattern[m][:, None]
        acc = srgb_to_linear(palette[key + 'Accent'])
        out[m] = base * (1 - accent[m][:, None]) + acc * accent[m][:, None]
    return out


def encode(colour, nmap, r, valid):
    colour, nmap, r, c = colour.copy(), nmap.copy(), r.copy(), cover.copy()
    dilate([colour, nmap, r, c], valid, 16)
    srgb = np.where(colour <= .0031308, colour * 12.92, 1.055 * np.clip(colour, 0, None) ** (1 / 2.4) - .055)
    a = np.concatenate([np.clip(srgb, 0, 1), np.clip(c, 0, 1)[..., None]], -1)
    nm = nmap / np.linalg.norm(nmap, axis=-1, keepdims=True)
    d = np.concatenate([nm * .5 + .5, r[..., None]], -1)
    return (np.clip(a * 255 + .5, 0, 255).astype(np.uint8), np.clip(d * 255 + .5, 0, 255).astype(np.uint8))


home_a, home_d = encode(kit_layer(LOOK['home']), normal, rough, mask)
away_a, away_d = encode(kit_layer(LOOK['away']), normal, rough, mask)
# Unused texels keep a flat neutral normal and their tile's average colour after dilation.
A = np.concatenate([home_a, away_a], 0); D = np.concatenate([home_d, away_d], 0)
Image.fromarray(A, 'RGBA').save(C.OUT / 'player-albedo.png')
Image.fromarray(D, 'RGBA').save(C.OUT / 'player-normal-roughness.png')
coverage = {k: float((obj == i).sum()) / (T * T) for i, k in enumerate(OBJS)}
(C.OUT / 'atlas-report.json').write_text(json.dumps({'tileCoverage': coverage, 'folds': fold_report, 'seconds': time.time() - started}, indent=2))
print('ATLAS_PAINTED', json.dumps(coverage), f'{time.time() - started:.1f}s', flush=True)
