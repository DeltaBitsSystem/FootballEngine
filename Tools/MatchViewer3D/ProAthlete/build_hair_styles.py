"""Step 2b: build the modular appearance parts (hair styles, beard shells, long sleeves) on the live body.

    blender -b -t 1 --python-exit-code 1 --python Tools/MatchViewer3D/ProAthlete/build_hair_styles.py

Reads Pro-Athlete/kit.blend (rig, garments, the skin with its sunken scalp) and the unsunk head of body.blend.
Writes Pro-Athlete/styles.blend, which replaces the single sculpted hair with every catalogue part, and
styles-report.json, which the UV, paint and pack steps read. The catalogue lives in appearance.json; its ids and
part numbers are the runtime contract (FootballEngine.Domain.HairStyle / BeardStyle / SleeveLength).

Hair is a shell over a ray envelope of the head: from the head centre, every direction keeps the outermost skin
surface, so a style never dips into the sunken scalp and a style that covers the ears passes over them. The region
is the measured classic hairline lowered per style, so every style covers the scalp the old sculpted hair hid.
"""
import importlib.util, json, math, sys
from pathlib import Path
import bpy, bmesh
import numpy as np
from mathutils import Vector, noise
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('pa_common', Path(__file__).with_name('common.py'))
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
sys.path.insert(0, str(Path(__file__).parent))
import hair_groom as G
CAT = json.loads(Path(__file__).with_name('appearance.json').read_text())
HL = json.loads((C.OUT / 'kit-report.json').read_text())['hairline']
LM = {k: Vector(v) for k, v in json.loads((C.OUT / 'body-report.json').read_text())['landmarks'].items()}
OPENINGS = json.loads((C.OUT / 'kit-openings.json').read_text())
SEED = 7731

bpy.ops.wm.open_mainfile(filepath=str(C.OUT / 'kit.blend'))
rig = bpy.data.objects['FINAL_Rig']
skin = bpy.data.objects['FE Skin']
with bpy.data.libraries.load(str(C.OUT / 'body.blend')) as (src, dst):
    dst.objects = ['FE Skin']
body = dst.objects[0]
body.name = 'BODY Skin'
# The weight transfer reads its source through the depsgraph, so the reference skin must be in the scene.
bpy.context.scene.collection.objects.link(body)
body.modifiers.clear()
CENTRE = Vector(CAT['headCentre'])


def smooth(a, b, x):
    t = min(1.0, max(0.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def world_points(obj):
    mw = obj.matrix_world
    return [mw @ v.co for v in obj.data.vertices]


def head_bvh(obj, z_min):
    pts = world_points(obj)
    polys = [tuple(p.vertices) for p in obj.data.polygons if all(pts[i].z > z_min for i in p.vertices)]
    return BVHTree.FromPolygons(pts, polys)


# The unsunk head decides the envelope; the kit skin's scalp was pushed under the old hair and would dent it.
HEAD = head_bvh(body, 1.50)


def restore_scalp():
    """Lift the scalp the old sculpted hair had sunk back onto the body's head.

    Every style now owns its hairline: a raised front hairline or a shaved head would otherwise show the dent."""
    from mathutils.kdtree import KDTree
    ref = world_points(body)
    tree = KDTree(len(ref))
    for i, p in enumerate(ref):
        if p.z > 1.55:
            tree.insert(p, i)
    tree.balance()
    inv = skin.matrix_world.inverted()
    scalp = skin.data.attributes['fe_scalp']
    moved = 0
    for v in skin.data.vertices:
        p = skin.matrix_world @ v.co
        if p.z < 1.6 or scalp.data[v.index].value <= 0.0:
            continue
        q, _i, d = tree.find(p)
        if q is not None and 1e-5 < d < CAT['scalpRestore']:
            v.co = inv @ q
            moved += 1
    skin.data.update()
    return moved


def classic_line(p):
    az = math.degrees(abs(math.atan2(p.x, -(p.y - HL['centreY']))))
    return az, HL['top'] - float(np.interp(az, HL['azimuthDeg'], HL['drop']))


def inside_of(style, p):
    """Signed height above the style's hairline at p; positive inside the hair."""
    az, line = classic_line(p)
    below = style['below']
    return p.z - (line - float(np.interp(az, below['azimuthDeg'], below['metres'])))


def envelope(directions, adjacency, passes):
    r = np.empty(len(directions))
    for i, d in enumerate(directions):
        hit = HEAD.ray_cast(CENTRE + d * 0.4, -d, 0.4)
        r[i] = (hit[0] - CENTRE).length if hit[0] is not None else np.nan
    # Directions that leave through the neck hit nothing; they take their neighbours' radius.
    for _ in range(64):
        missing = np.isnan(r)
        if not missing.any():
            break
        for i in np.nonzero(missing)[0]:
            ring = [r[j] for j in adjacency[i] if not np.isnan(r[j])]
            if ring:
                r[i] = sum(ring) / len(ring)
    # A closing pass fills the hollows behind the ears and over the sunken temples; it never cuts into the head.
    base = r.copy()
    for _ in range(passes):
        r = np.maximum(base, np.array([np.mean(r[adjacency[i]]) for i in range(len(r))]))
    return r


def new_object(name, bm, material):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    me.materials.append(bpy.data.materials[material])
    for poly in me.polygons:
        poly.use_smooth = True
    return obj


def bind(obj, rigid_head=False):
    """Weights from the body skin; parts that hang free of the scalp follow the head rigidly."""
    obj.parent = rig
    transfer = obj.modifiers.new('weights', 'DATA_TRANSFER')
    transfer.object = body
    transfer.use_vert_data = True
    transfer.data_types_verts = {'VGROUP_WEIGHTS'}
    transfer.vert_mapping = 'POLYINTERP_NEAREST'
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.datalayout_transfer(modifier=transfer.name)
    bpy.ops.object.modifier_apply(modifier=transfer.name)
    rigid = obj.data.attributes.get('fe_head_rigid')
    if rigid is not None:
        head = obj.vertex_groups['head']
        for v in obj.data.vertices:
            if rigid.data[v.index].value > .5:
                for g in obj.vertex_groups:
                    g.remove([v.index])
                head.add([v.index], 1.0, 'REPLACE')
    arm = obj.modifiers.new('Armature', 'ARMATURE')
    arm.object = rig


def ico_sphere():
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=CAT['sphereSubdivisions'], radius=1.0)
    bm.verts.ensure_lookup_table()
    return bm


def sphere_frame():
    bm = ico_sphere()
    dirs = [v.co.normalized() for v in bm.verts]
    adjacency = [np.array([e.other_vert(v).index for e in v.link_edges]) for v in bm.verts]
    bm.free()
    return dirs, adjacency


DIRS, ADJ = sphere_frame()
R_PLAIN = envelope(DIRS, ADJ, CAT['envelopeSmoothing'])


def thickness(style, p, d, inside):
    span = max(1e-6, HL['top'] - (HL['top'] - max(HL['drop'])))
    crown = min(1.0, max(0.0, inside / 0.07)) * (0.4 + 0.6 * min(1.0, max(0.0, (p.z - (HL['top'] - max(HL['drop']))) / span)))
    side = min(1.0, abs(p.x - CENTRE.x) / 0.09)
    front = min(1.0, max(0.0, -(p.y - CENTRE.y) / 0.09)) * min(1.0, crown * 2)
    crest = 1.0
    if 'sideFade' in style:
        a, b = style['sideFade']
        crest = 1 - smooth(a, b, abs(p.x - CENTRE.x))
    n = noise.noise(p * style['noiseScale'] + Vector((SEED, 0, 0)))
    t = style['base'] + style['crown'] * crown * crest + style['side'] * side * (1 - crest if 'sideFade' in style else 1)
    t += style['front'] * front + style['noise'] * n * (0.3 + 0.7 * crown)
    # A round mass: it leaves the skin steeply behind the hairline and keeps one thickness over the whole head.
    t += style.get('puff', 0.0) * math.sqrt(max(0.0, 1 - (1 - min(1.0, max(0.0, inside / 0.045))) ** 2))
    return max(t, style['base'] * 0.5)


def add_clumps(bm, style, inside_l):
    """Curly hair grows in clumps: a finer shell pushed in and out at two scales, so the silhouette breaks into
    organic lumps instead of a smooth dome. The hairline keeps its shape; the clumps grow in behind the fringe."""
    clumps = style['clumps']
    for _ in range(clumps['subdivide']):
        bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=1, use_grid_fill=True)
    (low, mid), (a_low, a_mid) = clumps['frequency'], clumps['amplitude']
    fringe = CAT['fringeWidth']
    for v in bm.verts:
        offset = v.co - CENTRE
        # Frequencies are cycles per metre of head space, so the lumps keep their size whatever the shell's radius.
        lumps = noise.noise(offset * low + Vector((SEED, 0, 0))) * a_low
        # Inverted ridges: rounded clump crowns with creases between them.
        crowns = ((1 - abs(noise.noise(offset * mid + Vector((0, SEED, 0))))) - 0.5) * 2 * a_mid
        v.co = v.co + offset.normalized() * (lumps + crowns) * smooth(0, 2 * fringe, v[inside_l])
    bm.normal_update()


def add_locks(bm, style, shell, inside_l, rigid, card, swinging, uv):
    """The style's combed locks (hair_groom.py), sharing the shell's mesh so a haircut stays one part."""
    head = G.Head(CENTRE, DIRS, shell)
    verts, normals, uvs, faces, free, swing = G.groom(head, style['locks'], lambda p: inside_of(style, Vector(p)), SEED)
    made = []
    for co, loose, sway in zip(verts, free, swing):
        v = bm.verts.new(co)
        v[inside_l], v[card] = 1.0, 1.0
        v[rigid] = 1.0 if loose else 0.0
        v[swinging] = sway
        made.append(v)
    for quad in faces:
        f = bm.faces.new([made[i] for i in quad])
        for loop, i in zip(f.loops, quad):
            loop[uv].uv = uvs[i]
    return dict(zip(made, normals))


def build_hair(style):
    bm = ico_sphere()
    inside_l = bm.verts.layers.float.new('fe_hair_inside')
    rigid = bm.verts.layers.float.new('fe_head_rigid')
    card = bm.verts.layers.float.new('fe_hair_card')
    # Exported with the pack (leading underscore): how far the match lets each vertex trail the head (HairSwing.fs).
    swinging = bm.verts.layers.float.new('_SWING')
    uv = bm.loops.layers.uv.new('Locks')
    radii = R_PLAIN
    fringe = CAT['fringeWidth']
    shell = []
    for v, d, r in zip(bm.verts, DIRS, radii):
        surface = CENTRE + d * r
        inside = inside_of(style, surface)
        v[inside_l] = inside
        lift = thickness(style, surface, d, inside) * smooth(-fringe * .25, fringe, inside)
        shell.append(r + max(lift, CAT['outsideLift']))
        v.co = CENTRE + d * shell[-1]
    # Faces wholly past the fringe never show hair; the fringe itself fades out in the painted coverage.
    dead = [f for f in bm.faces if all(v[inside_l] < -fringe for v in f.verts)]
    bmesh.ops.delete(bm, geom=dead, context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')

    if 'clumps' in style:
        add_clumps(bm, style, inside_l)
    bm.normal_update()
    locks = add_locks(bm, style, shell, inside_l, rigid, card, swinging, uv) if 'locks' in style else {}
    # New vertices take the slots of deleted ones, so the order of creation is not the order of the mesh.
    normals = [tuple(locks.get(v, v.normal)) for v in bm.verts]
    obj = new_object(f"FE Hair {style['id']}", bm, 'FE hair')
    # The locks carry the round of the head in their normals; their own planes would light each one as a scrap of paper.
    obj.data.normals_split_custom_set_from_vertices(normals)
    bind(obj)
    return obj


def beard_rank(p, lips, lip_c):
    """Shared with paint_atlas.py: 1 on chin and moustache, lower on cheeks and sideburns, 0 outside the beard."""
    b = CAT['beard']
    out = b['outline']
    az = math.degrees(abs(math.atan2(p.x, -(p.y - HL['centreY']))))
    dz = p.z - lip_c.z
    top = float(np.interp(az, out['azimuthDeg'], out['top']))
    bottom = float(np.interp(az, out['azimuthDeg'], out['bottom']))
    soft_top = float(np.interp(az, out['azimuthDeg'], out['softTop']))
    back_in, back_out = b['sideburnBack']
    inside = smooth(0, soft_top, top - dz) * smooth(0, b['softBottom'], dz - bottom) * smooth(back_out, back_in, az)
    core = b['core']
    lower = 1 - core['side']
    weight = (1 - lower * smooth(*core['azimuthDeg'], az)) * (1 - lower * smooth(*core['belowChin'], dz))
    # Growth thins toward the lips and at the mouth's corners, where moustache and chin meet in a real beard.
    corner = math.exp(-((abs(p.x) - MOUTH_HALF) ** 2 + dz ** 2) / b['mouthCorner']['radius'] ** 2)
    clear = (1 - smooth(*b['lipClearance'], lips)) * (1 - b['mouthCorner']['depth'] * corner)
    return inside * weight * clear


def lip_points():
    lips = skin.data.attributes['fe_lips']
    return [skin.matrix_world @ v.co for v in skin.data.vertices if lips.data[v.index].value > .5]


def lip_centre():
    pts = lip_points()
    return sum(pts, Vector()) / len(pts)


def add_beard_cards(bm, style, lip_c, rank_l, card_l, uv_l):
    """Layered beard hair cards along jaw, chin, cheeks and moustache so full/short beards break their silhouette
    into real hairs instead of reading as a smooth clay mask."""
    count = style.get('cardCount', 0)
    if count <= 0:
        return {}
    rng = np.random.default_rng(SEED + style['part'] * 97)
    start = style['threshold'] + CAT['beard']['shellInset'] + 0.12
    lips_attr = skin.data.attributes['fe_lips']
    lip_tree = BVHTree.FromPolygons([skin.matrix_world @ v.co for v in skin.data.vertices],
                                    [tuple(p.vertices) for p in skin.data.polygons])
    # Collect candidate shell vertices strictly inside dense beard, clear of lips and rear cheek edges (no cheek barbs).
    shell_verts = []
    for v in bm.verts:
        if v[rank_l] <= start:
            continue
        p_w = skin.matrix_world @ v.co
        az = math.degrees(abs(math.atan2(p_w.x, -(p_w.y - HL['centreY']))))
        if az > 56.0:
            continue
        _, _, fi, _ = lip_tree.find_nearest(p_w)
        if fi is not None:
            lip_val = sum(lips_attr.data[i].value for i in skin.data.polygons[fi].vertices) / len(skin.data.polygons[fi].vertices)
            if lip_val > 0.12:
                continue
        shell_verts.append(v)
    if not shell_verts:
        return {}
    pts = np.array([list(v.co) for v in shell_verts], float)
    nrms = np.array([list(v.normal) for v in shell_verts], float)
    ranks = np.array([v[rank_l] for v in shell_verts], float)
    weights = np.clip((ranks - start) / max(1.0 - start, 0.1), 0.15, 1.0)
    weights /= weights.sum()

    chosen_idx = []
    chosen_pts = []
    for _ in range(min(count, len(shell_verts))):
        cands = rng.choice(len(shell_verts), size=8, p=weights)
        if chosen_pts:
            taken = np.array(chosen_pts)
            best = max(cands, key=lambda idx: float(np.linalg.norm(taken - pts[idx], axis=1).min()))
        else:
            best = int(cands[0])
        chosen_idx.append(int(best))
        chosen_pts.append(pts[best])

    length_lo, length_hi = style.get('cardLength', [0.005, 0.0095])
    width_base = style.get('cardWidth', 0.0072)
    lift_deg = style.get('cardLiftDeg', 7.0)
    segs = style.get('cardSegments', 2)
    lip_z = float(lip_c.z)

    locks_normals = {}
    for idx in chosen_idx:
        p0 = pts[idx]
        n0 = G.unit(nrms[idx])
        r_val = ranks[idx]
        is_moustache = p0[2] > lip_z + 0.003 and abs(p0[0]) < MOUTH_HALF * 1.15
        if is_moustache:
            want = np.array([np.sign(p0[0]) * 0.42 if abs(p0[0]) > 0.003 else 0.0, -0.1, -0.9])
            L = rng.uniform(length_lo * 0.55, length_hi * 0.62)
            w = width_base * rng.uniform(0.68, 0.90)
        else:
            cheek_scale = 0.65 + 0.40 * smooth(0.35, 0.95, r_val)
            # Strictly downward along the jaw/chin so no card pokes horizontally outward as a cheek barb.
            want = np.array([0.0, 0.15, -1.0])
            L = rng.uniform(length_lo, length_hi) * cheek_scale
            w = width_base * rng.uniform(0.80, 1.12)
        tangent = want - n0 * float(want @ n0)
        if np.linalg.norm(tangent) < 1e-4:
            tangent = np.array([0.0, 0.0, -1.0])
        tangent = G.turned(G.unit(tangent), n0, math.radians(rng.normal(0.0, 8.0)))
        lift = math.radians(lift_deg * rng.uniform(0.5, 1.15))
        step = L / segs
        path = [p0 - n0 * 0.0010]
        outward = [n0]
        cur = path[0].copy()
        for k in range(segs):
            t = (k + 0.5) / segs
            rise = lift * (1.0 - 0.85 * t)
            move = G.unit(tangent * math.cos(rise) + n0 * math.sin(rise))
            cur = cur + move * step
            path.append(cur.copy())
            outward.append(n0)
        v_list, n_list, uv_list, f_list = G.strip(
            np.array(path), np.array(outward), w, 0.62, math.radians(rng.normal(0.0, 8.0)), rng
        )
        made = []
        for co, n_vec in zip(v_list, n_list):
            v = bm.verts.new(co)
            v[rank_l] = max(r_val, 0.85)
            v[card_l] = 1.0
            made.append(v)
            locks_normals[v] = n_vec
        for quad in f_list:
            f = bm.faces.new([made[i] for i in quad])
            for loop, i in zip(f.loops, quad):
                loop[uv_l].uv = uv_list[i]
    return locks_normals


def build_beard(style, lip_c):
    me = skin.data
    lips = me.attributes['fe_lips']
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    rank = bm.verts.layers.float.new('fe_beard_rank')
    card = bm.verts.layers.float.new('fe_hair_card')
    uv = bm.loops.layers.uv.new('Locks')
    for v in bm.verts:
        v[rank] = beard_rank(skin.matrix_world @ v.co, lips.data[v.index].value, lip_c)
        v[card] = 0.0
    keep = {f for f in bm.faces if any(v[rank] > .01 for v in f.verts)}
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f not in keep], context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.normal_update()
    for v in bm.verts:
        p_w = skin.matrix_world @ v.co
        # Organic hair-clump micro-variation breaks the smooth rubber-mask offset of the beard undercoat.
        tuft = noise.noise(p_w * 95.0 + Vector((SEED, style['part'] * 13.0, 0.0))) * 0.28
        lift = style['thickness'] * (1.0 + tuft) * smooth(.02, .40, v[rank])
        v.co = v.co + v.normal * max(CAT['outsideLift'], lift)
    bm.normal_update()
    card_normals = add_beard_cards(bm, style, lip_c, rank, card, uv)
    normals = [tuple(card_normals.get(v, v.normal)) for v in bm.verts]
    obj = new_object(f"FE Beard {style['id']}", bm, 'FE hair')
    obj.data.normals_split_custom_set_from_vertices(normals)
    bind(obj)
    return obj


def arm_polyline(side):
    bones = rig.data.bones
    return [rig.matrix_world @ bones[f'upper_arm.{side}'].head_local, rig.matrix_world @ bones[f'forearm.{side}'].head_local,
            rig.matrix_world @ bones[f'hand.{side}'].head_local]


def arc_length(points, p):
    """Arc length of the closest point to p along a polyline."""
    best, s, run = None, 0.0, 0.0
    for a, b in zip(points, points[1:]):
        ab = b - a
        t = min(1.0, max(0.0, (p - a).dot(ab) / ab.length_squared))
        d = (a + ab * t - p).length
        if best is None or d < best:
            best, s = d, run + ab.length * t
        run += ab.length
    return s


def build_sleeves():
    spec_ = CAT['sleeve']
    me = body.data
    groups = {g.index: g.name for g in body.vertex_groups}
    hems = {}
    for loop in OPENINGS.get('FE Jersey', []):
        if loop['lateral'] > .1:
            q = np.array(loop['points']).mean(0)
            hems['L' if q[0] > 0 else 'R'] = Vector(q)
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    deform = bm.verts.layers.deform.active
    keep = set()
    for v in bm.verts:
        w = {groups[g]: x for g, x in v[deform].items()}
        side = 'L' if v.co.x > 0 else 'R'
        arm = w.get(f'upper_arm.{side}', 0) + w.get(f'forearm.{side}', 0) + w.get(f'elbow_support.{side}', 0)
        hand = sum(x for n, x in w.items() if n.startswith(('hand.', 'thumb', 'index', 'middle', 'ring', 'little')))
        if arm < .5 or hand > .2 or side not in hems:
            continue
        line = arm_polyline(side)
        s = arc_length(line, v.co)
        hem = arc_length(line, hems[side])
        wrist = (line[1] - line[0]).length + (line[2] - line[1]).length
        if hem - spec_['insideShortSleeve'] < s < wrist:
            keep.add(v)
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if not all(v in keep for v in f.verts)], context='FACES')
    # The cuff ends in a straight cut across the arm: ending it at the body's own faces left a stepped edge.
    for side in 'LR':
        _shoulder, elbow, hand = arm_polyline(side)
        axis = (hand - elbow).normalized()
        half = [f for f in bm.faces if (f.calc_center_median().x > 0) == (side == 'L')]
        parts = half + list({e for f in half for e in f.edges}) + list({v for f in half for v in f.verts})
        bmesh.ops.bisect_plane(bm, geom=parts, plane_co=hand - axis * spec_['wristClearance'], plane_no=axis, clear_outer=True)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.normal_update()
    for v in bm.verts:
        v.co = v.co + v.normal * spec_['standoff']
    bm.normal_update()
    obj = new_object('FE Sleeve long', bm, 'FE jersey')
    for g in list(obj.vertex_groups):
        obj.vertex_groups.remove(g)
    bind(obj)
    return obj


def fit_collar_to_neck():
    """Smooth the crew collar rim curve and tuck the upper inner lining cleanly beneath the outer ribbed band so
    no dark hollow wedges peek beside slender or thick necks, and no polygonal faceting shows along the neckline."""
    jersey = bpy.data.objects.get('FE Jersey')
    if jersey is None:
        return 0
    mats = [m.name for m in jersey.data.materials]
    if 'FE trim' not in mats:
        return 0
    trim_idx = mats.index('FE trim')
    inner = jersey.data.attributes.get('fe_inner')
    if inner is None:
        return 0
    trim_verts = {i for p in jersey.data.polygons if p.material_index == trim_idx for i in p.vertices}
    # Build same-layer neighbour map on the collar so Laplacian smoothing keeps outer and inner shells clean.
    adj = {i: set() for i in trim_verts}
    for p in jersey.data.polygons:
        if p.material_index != trim_idx:
            continue
        vs = list(p.vertices)
        for a, b in zip(vs, vs[1:] + vs[:1]):
            if (inner.data[a].value > 0.5) == (inner.data[b].value > 0.5):
                adj[a].add(b)
                adj[b].add(a)
    # 5 gentle passes of tangential curve smoothing remove polygonal kinks along the neckline and clavicle curve.
    for _ in range(5):
        new_co = {}
        for idx, nbrs in adj.items():
            if len(nbrs) < 2:
                continue
            v = jersey.data.vertices[idx]
            if v.co.z < 1.44:
                continue
            avg = sum((jersey.data.vertices[n].co for n in nbrs), Vector()) / len(nbrs)
            new_co[idx] = v.co.lerp(avg, 0.38)
        for idx, co in new_co.items():
            jersey.data.vertices[idx].co = co
    # Drop the inner collar and upper-shoulder inner lining cleanly below the outer rim so dark back-facing walls
    # never peek above the neckline on either slender or thick necks.
    moved = 0
    for v in jersey.data.vertices:
        if inner.data[v.index].value <= 0.5:
            continue
        if v.co.z > 1.485:
            w = smooth(1.485, 1.545, v.co.z)
            # Tuck downward and slightly outward toward the outer collar wall so no dark cavity gap shows beside the neck.
            v.co.z -= 0.0085 * w
            if abs(v.co.x) > 0.04:
                v.co.x *= (1.0 - 0.03 * w)
            moved += 1
    jersey.data.update()
    return moved


report = {'parts': [], 'hairline': HL, 'scalpRestored': restore_scalp(), 'collarFitted': fit_collar_to_neck()}
old = bpy.data.objects.get('FE Hair')
if old is not None:
    bpy.data.objects.remove(old, do_unlink=True)
for style in CAT['hair']:
    o = build_hair(style)
    report['parts'].append({'object': o.name, 'kind': 'hair', 'id': style['id'], 'part': style['part'],
                            'triangles': sum(len(p.vertices) - 2 for p in o.data.polygons)})
lip_c = lip_centre()
MOUTH_HALF = max(abs(q.x) for q in lip_points())
report['lipCentre'] = list(lip_c)
report['mouthHalfWidth'] = MOUTH_HALF
for style in CAT['beard']['styles']:
    if 'part' in style:
        o = build_beard(style, lip_c)
        report['parts'].append({'object': o.name, 'kind': 'beard', 'id': style['id'], 'part': style['part'],
                                'triangles': sum(len(p.vertices) - 2 for p in o.data.polygons)})
o = build_sleeves()
report['parts'].append({'object': o.name, 'kind': 'sleeve', 'id': CAT['sleeve']['id'], 'part': CAT['sleeve']['part'],
                        'triangles': sum(len(p.vertices) - 2 for p in o.data.polygons)})
bpy.data.objects.remove(body, do_unlink=True)
for entry in report['parts']:
    assert entry['triangles'] > 50, entry
(C.OUT / 'styles-report.json').write_text(json.dumps(report, indent=2))
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(C.OUT / 'styles.blend'))
print('STYLES_BUILT', json.dumps([(p['id'], p['triangles']) for p in report['parts']]), flush=True)
