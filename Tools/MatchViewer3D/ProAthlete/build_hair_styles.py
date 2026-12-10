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
R_EARS = envelope(DIRS, ADJ, CAT['envelopeSmoothing'] * 4)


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


def add_tail(bm, style, rigid, extra):
    tail = style['tail']
    az = math.radians(tail['azimuthDeg'])
    d = Vector((math.sin(az), -math.cos(az), 0)).normalized()
    base = Vector((CENTRE.x, CENTRE.y, tail['z'])) + d * 0.085
    rings, segments, previous = 12, 14, None
    for k in range(rings + 1):
        s = k / rings
        # Gathered at the tie, then the hair falls back and down under its own weight.
        centre = base + d * (0.035 * math.sin(s * math.pi / 2)) + Vector((0, 0, -tail['length'] * tail['drop'] * s * s))
        radius = tail['radius'] + (tail['tipRadius'] - tail['radius']) * s ** 1.2
        axis = (d * 0.6 + Vector((0, 0, -1)) * (0.4 + s)).normalized()
        u = d.cross(Vector((0, 0, 1))).normalized()
        w = axis.cross(u).normalized()
        ring = []
        for j in range(segments):
            a = 2 * math.pi * j / segments
            wob = 1 + 0.08 * math.sin(a * 5 + s * 7)
            v = bm.verts.new(centre + (u * math.cos(a) + w * math.sin(a)) * radius * wob)
            v[rigid] = 1.0
            v[extra] = 1.0
            ring.append(v)
        if previous:
            for j in range(segments):
                bm.faces.new((previous[j], previous[(j + 1) % segments], ring[(j + 1) % segments], ring[j]))
        previous = ring
    tip = bm.verts.new(sum((v.co for v in previous), Vector()) / segments + Vector((0, 0, -0.01)))
    tip[rigid] = 1.0
    tip[extra] = 1.0
    for j in range(segments):
        bm.faces.new((previous[j], previous[(j + 1) % segments], tip))


def add_knot(bm, style, rigid, extra, radius_at):
    knot = style['knot']
    az, el = math.radians(knot['azimuthDeg']), math.radians(knot['elevationDeg'])
    d = Vector((math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el))).normalized()
    centre = CENTRE + d * (radius_at(d) + knot['radius'] * 0.7)
    res = bmesh.ops.create_icosphere(bm, subdivisions=3, radius=knot['radius'])
    sx, sy, sz = knot['squash']
    for v in res['verts']:
        q = v.co.normalized()
        # Wrapped bands of hair around the knot, so it reads as gathered hair and not as a ball.
        wrap = 0.12 * math.sin(math.atan2(q.y, q.x) * knot['bands'] + q.z * 8)
        v.co = centre + Vector((q.x * sx, q.y * sy, q.z * sz)) * knot['radius'] * (1 + wrap * 0.35)
        v[rigid] = 1.0
        v[extra] = 1.0


def build_hair(style):
    bm = ico_sphere()
    inside_l = bm.verts.layers.float.new('fe_hair_inside')
    rigid = bm.verts.layers.float.new('fe_head_rigid')
    extra = bm.verts.layers.float.new('fe_hair_extra')
    radii = R_EARS if style.get('coversEars') else R_PLAIN
    fringe = CAT['fringeWidth']
    for v, d, r in zip(bm.verts, DIRS, radii):
        surface = CENTRE + d * r
        inside = inside_of(style, surface)
        v[inside_l] = inside
        lift = thickness(style, surface, d, inside) * smooth(-fringe * .25, fringe, inside)
        v.co = CENTRE + d * (r + max(lift, CAT['outsideLift']))
    # Faces wholly past the fringe never show hair; the fringe itself fades out in the painted coverage.
    dead = [f for f in bm.faces if all(v[inside_l] < -fringe for v in f.verts)]
    bmesh.ops.delete(bm, geom=dead, context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')

    def radius_at(direction):
        i = max(range(len(DIRS)), key=lambda k: DIRS[k].dot(direction))
        return radii[i] + thickness(style, CENTRE + direction * radii[i], direction, 0.05)

    if 'clumps' in style:
        add_clumps(bm, style, inside_l)
    if 'tail' in style:
        add_tail(bm, style, rigid, extra)
    if 'knot' in style:
        add_knot(bm, style, rigid, extra, radius_at)
    bm.normal_update()
    obj = new_object(f"FE Hair {style['id']}", bm, 'FE hair')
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


def build_beard(style, lip_c):
    me = skin.data
    lips = me.attributes['fe_lips']
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    rank = bm.verts.layers.float.new('fe_beard_rank')
    for v in bm.verts:
        v[rank] = beard_rank(skin.matrix_world @ v.co, lips.data[v.index].value, lip_c)
    keep = {f for f in bm.faces if any(v[rank] > .01 for v in f.verts)}
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f not in keep], context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bm.normal_update()
    for v in bm.verts:
        v.co = v.co + v.normal * max(CAT['outsideLift'], style['thickness'] * smooth(.02, .35, v[rank]))
    bm.normal_update()
    obj = new_object(f"FE Beard {style['id']}", bm, 'FE hair')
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
        if hem - spec_['insideShortSleeve'] < s < wrist - spec_['wristClearance']:
            keep.add(v)
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if not all(v in keep for v in f.verts)], context='FACES')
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


report = {'parts': [], 'hairline': HL, 'scalpRestored': restore_scalp()}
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
