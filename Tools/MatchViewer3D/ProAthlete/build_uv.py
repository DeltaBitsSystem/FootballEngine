"""Step 3a: lay every surface into the runtime 4x4 atlas and export a rasterisable surface sample.

blender -b --python-exit-code 1 --python Tools/MatchViewer3D/ProAthlete/build_uv.py
Reads Pro-Athlete/styles.blend, writes Pro-Athlete/uv.blend and surface-sample.npz (consumed by paint_atlas.py).

The atlas holds neutral shading and masks, not team colours, so all sixteen tiles are geometry or glyphs
(ATLAS_TILES in common.py). The face, the arms and the legs have a tile each: they are the skin a camera sees, and
sharing one tile left the face about 450 px across and a thigh too coarse for its muscles. Each hair style owns a quarter tile, because the painter works from 3D positions and two
styles in one place would paint over each other.
"""
import importlib.util, json, math, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).parent))
import bpy, bmesh
import numpy as np

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('pa_common', Path(__file__).with_name('common.py'))
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
import hair_groom as G

bpy.ops.wm.open_mainfile(filepath=str(C.OUT / 'styles.blend'))
STYLES = json.loads((C.OUT / 'styles-report.json').read_text())
BASE = ['FE Skin', 'FE Eyes', 'FE Jersey', 'FE Shorts', 'FE Socks', 'FE Boots']
PARTS = [p['object'] for p in STYLES['parts']]
objs = [bpy.data.objects[n] for n in BASE + PARTS]
TILE = {name: i for i, name in enumerate(C.ATLAS_TILES)}
# Island density multiplier on the arm tile: hands are the next thing close cameras read after the face.
HAND_DENSITY = 1.5
QUARTERS = [(0, 0), (.5, 0), (0, .5), (.5, .5)]

# Where every corner of a combed lock sits on its painted strip, kept aside while the shells are unwrapped.
LOCKS = {}
for o in objs:
    if 'Locks' in o.data.uv_layers:
        card = o.data.attributes['fe_hair_card'].data
        on_card = {p.index for p in o.data.polygons if all(card[i].value > .5 for i in p.vertices)}
        LOCKS[o.name] = on_card, [tuple(d.uv) for d in o.data.uv_layers['Locks'].data]

for o in objs:
    me = o.data
    atlas = me.uv_layers.new(name='Atlas')
    if o.name == 'FE Skin' and 'UVMap' in me.uv_layers:
        src = me.uv_layers['UVMap'].data
        for i, d in enumerate(atlas.data):
            d.uv = src[i].uv
    me.uv_layers.active = atlas
    for uv in [u for u in me.uv_layers if u.name != 'Atlas']:
        me.uv_layers.remove(uv)

bpy.context.scene.tool_settings.use_uv_select_sync = True


def material_tile(obj, poly):
    return obj.data.materials[poly.material_index].name.replace('FE ', '')


def uv_islands(bm, uv, faces):
    faces = set(faces)
    key = lambda l: (round(l[uv].uv.x, 6), round(l[uv].uv.y, 6))
    seen, islands = set(), []
    for f in faces:
        if f in seen:
            continue
        stack, island = [f], []
        seen.add(f)
        while stack:
            x = stack.pop(); island.append(x)
            for l in x.loops:
                for e_link in l.edge.link_loops:
                    g = e_link.face
                    if g in seen or g not in faces:
                        continue
                    a, b = key(l), key(l.link_loop_next)
                    c, d = key(e_link), key(e_link.link_loop_next)
                    if {a, b} == {c, d}:
                        seen.add(g); stack.append(g)
        islands.append(island)
    return islands


def skin_split():
    """The skin's faces by tile. An island goes to the face tile when it is mostly head; the rest splits by the bone that
    carries it, so the shoulder and the hip gain a seam, which the kit covers."""
    o = bpy.data.objects['FE Skin']
    bm = bmesh.new(); bm.from_mesh(o.data)
    uv = bm.loops.layers.uv['Atlas']; dl = bm.verts.layers.deform.active
    gid = {g.name: g.index for g in o.vertex_groups}
    head_ids = {gid['head']}
    hand_names = ('hand.', 'thumb', 'index', 'middle', 'ring', 'little')
    ids = lambda *names: {gid[n] for n in gid if n.startswith(names)}
    hand_ids, arm_ids = ids(*hand_names), ids('upper_arm', 'forearm', 'elbow_support', *hand_names)
    leg_ids = ids('thigh', 'shin', 'knee_support', 'foot', 'toe')
    tiles, hand = {}, {}
    for island in uv_islands(bm, uv, bm.faces):
        verts = {v for f in island for v in f.verts}
        head = np.mean([sum(w for g, w in v[dl].items() if g in head_ids) for v in verts])
        hand_w = np.mean([sum(w for g, w in v[dl].items() if g in hand_ids) for v in verts])
        for f in island:
            share = lambda ids: np.mean([sum(w for g, w in v[dl].items() if g in ids) for v in f.verts])
            tiles[f.index] = 'face' if head > .5 else 'arm' if share(arm_ids) > .5 else 'leg' if share(leg_ids) > .5 else 'skin'
            hand[f.index] = hand_w
    bm.free()
    return tiles, hand


SKIN_TILES, HAND = skin_split()


def layout(members, tile, rect=(0, 0, 1, 1), mode='project', density=None):
    """UV the selected faces of `members` ({object: face filter}) and pack them into `rect` of `tile`."""
    if bpy.context.object and bpy.context.object.mode != 'OBJECT':
        bpy.ops.object.mode_set(mode='OBJECT')
    bpy.ops.object.select_all(action='DESELECT')
    for o in members:
        o.select_set(True)
    bpy.context.view_layer.objects.active = next(iter(members))
    bpy.ops.object.mode_set(mode='EDIT')
    for o, keep in members.items():
        bm = bmesh.from_edit_mesh(o.data)
        for f in bm.faces:
            f.select = keep(o, f)
        bmesh.update_edit_mesh(o.data)
    if mode == 'skin':
        bpy.ops.uv.average_islands_scale()
        if density:
            o = next(iter(members))
            bm = bmesh.from_edit_mesh(o.data); uv = bm.loops.layers.uv.active
            for island in uv_islands(bm, uv, [f for f in bm.faces if f.select]):
                factor = 1 + (HAND_DENSITY - 1) * float(np.mean([density.get(f.index, 0) for f in island]))
                loops = [l for f in island for l in f.loops]
                centre = sum((l[uv].uv for l in loops), loops[0][uv].uv.copy() * 0) / len(loops)
                for l in loops:
                    l[uv].uv = centre + (l[uv].uv - centre) * factor
            bmesh.update_edit_mesh(o.data)
    else:
        bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=.003, area_weight=0.0, scale_to_bounds=False)
        bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, margin=.006)
    col, row = tile % 4, tile // 4
    u0, v0, w, h = rect[0], rect[1], rect[2] - rect[0], rect[3] - rect[1]
    for o in members:
        bm = bmesh.from_edit_mesh(o.data); uv = bm.loops.layers.uv.active
        for f in bm.faces:
            if f.select:
                for l in f.loops:
                    u, v = (min(max(x, 0), 1) for x in l[uv].uv)
                    # Blender V is up and glTF flips it: rect rows count downward from the tile's top edge.
                    l[uv].uv = ((col + u0 + u * w) / 4, 1 - (row + v0 + (1 - v) * h) / 4)
        bmesh.update_edit_mesh(o.data)
    bpy.ops.object.mode_set(mode='OBJECT')


by_name = {o.name: o for o in objs}
garments = [by_name[n] for n in ('FE Jersey', 'FE Shorts', 'FE Socks')]
for name in ('jersey', 'shorts', 'socks', 'trim'):
    members = {o: (lambda o, f, name=name: material_tile(o, o.data.polygons[f.index]) == name) for o in garments
               if any(material_tile(o, p) == name for p in o.data.polygons)}
    if name == 'trim' and any(material_tile(by_name['FE Boots'], p) == 'trim' for p in by_name['FE Boots'].data.polygons):
        members[by_name['FE Boots']] = lambda o, f: material_tile(o, o.data.polygons[f.index]) == 'trim'
    layout(members, TILE[name])
layout({by_name['FE Boots']: lambda o, f: material_tile(o, o.data.polygons[f.index]) == 'boots'}, TILE['boots'])
layout({by_name['FE Eyes']: lambda o, f: True}, TILE['eyes'])
for name in ('skin', 'face', 'arm', 'leg'):
    layout({by_name['FE Skin']: lambda o, f, name=name: SKIN_TILES[f.index] == name}, TILE[name], mode='skin',
           density=HAND if name == 'arm' else None)
hair = [p for p in STYLES['parts'] if p['kind'] == 'hair']
hair_tiles = [i for i, n in enumerate(C.ATLAS_TILES) if n == 'hair']
for k, part in enumerate(hair):
    tile = hair_tiles[k // 4]
    qu, qv = QUARTERS[k % 4]
    o = by_name[part['object']]
    on_card, corners = LOCKS[o.name]
    split = .5 * G.CARD_FROM if on_card else .5
    layout({o: lambda o, f, on_card=on_card: f.index not in on_card}, tile, (qu, qv, qu + split, qv + .5))
    atlas = o.data.uv_layers['Atlas'].data
    for index in on_card:
        for li in o.data.polygons[index].loop_indices:
            u, along = corners[li]
            atlas[li].uv = ((tile % 4 + qu + split + u * (.5 - split)) / 4, 1 - (tile // 4 + qv + along * .5) / 4)
for k, part in enumerate(p for p in STYLES['parts'] if p['kind'] == 'beard'):
    o = by_name[part['object']]
    on_card, corners = LOCKS.get(o.name, (set(), []))
    split = G.CARD_FROM if on_card else 1.0
    layout({o: lambda o, f, on_card=on_card: f.index not in on_card}, TILE['beard'], (0, k * .5, split, k * .5 + .5))
    if on_card:
        atlas = o.data.uv_layers['Atlas'].data
        for index in on_card:
            for li in o.data.polygons[index].loop_indices:
                u, along = corners[li]
                atlas[li].uv = ((TILE['beard'] % 4 + split + u * (1.0 - split)) / 4,
                                1 - (TILE['beard'] // 4 + k * .5 + along * .5) / 4)
for part in (p for p in STYLES['parts'] if p['kind'] == 'sleeve'):
    layout({by_name[part['object']]: lambda o, f: True}, TILE['sleeve'])

def head_openness():
    """How much of the sky each vertex of the head sees past the head itself, 0 to 1, and 1 below the neck. The game
    has no such light of its own for a face: without it the eye sockets, the nostrils and the corners of the mouth were
    lit like a cheek, and every face looked flat and pale."""
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    verts, faces = [], []
    for name in ('FE Skin', 'FE Eyes'):
        me, first = by_name[name].data, len(verts)
        verts += [v.co.copy() for v in me.vertices]
        faces += [[first + i for i in f.vertices] for f in me.polygons]
    tree = BVHTree.FromPolygons(verts, faces)
    count, golden = 160, math.pi * (3 - math.sqrt(5))
    # Cosine spread about +Z, so every ray weighs the same.
    rays = [Vector((math.sqrt(k) * math.cos(i * golden), math.sqrt(k) * math.sin(i * golden), math.sqrt(1 - k)))
            for i in range(count) for k in ((i + .5) / count,)]
    me = by_name['FE Skin'].data
    out = np.ones(len(me.vertices), np.float32)
    for i, v in enumerate(me.vertices):
        if v.co.z < HEAD_FROM:
            continue
        turn = v.normal.to_track_quat('Z', 'Y')
        start = v.co + v.normal * .0006
        hits = 0.
        for ray in rays:
            distance = tree.ray_cast(start, turn @ ray, HEAD_REACH)[3]
            # A wall far off shades less than one close by, so nothing ends in a line at the reach.
            hits += 0 if distance is None else 1 - distance / HEAD_REACH
        out[i] = 1 - hits / count
    attribute = me.attributes.new('fe_open', 'FLOAT', 'POINT')
    attribute.data.foreach_set('value', out)
    return out


# From the collar up, in metres; and how far away a wall still shades: about an eye socket's width.
HEAD_FROM, HEAD_REACH = 1.40, .05
openness = head_openness()
print(f'head openness {openness.min():.2f} to 1', flush=True)

# Surface sample: triangles in glTF UV space with rest positions, normals and authored attributes.
landmarks = json.loads((C.OUT / 'body-report.json').read_text())['landmarks']
sample, report = {}, {'skinTriangles': {n: list(SKIN_TILES.values()).count(n) for n in ('skin', 'face', 'arm', 'leg')}}
for o in objs:
    me = o.data
    me.calc_loop_triangles()
    uv = me.uv_layers['Atlas'].data
    tris = me.loop_triangles
    loops = np.array([t.loops[:] for t in tris])
    verts = np.array([t.vertices[:] for t in tris])
    uvs = np.array([d.uv[:] for d in uv])[loops]
    uvs[..., 1] = 1 - uvs[..., 1]
    co = np.array([v.co[:] for v in me.vertices])
    nrm = np.array([v.normal[:] for v in me.vertices])
    centre = uvs.mean(1)
    tile = (np.clip(centre[:, 0] * 4, 0, 3).astype(int) + 4 * np.clip(centre[:, 1] * 4, 0, 3).astype(int))
    key = C.sample_key(o.name)
    sample[f'{key}_uv'] = uvs.astype(np.float32)
    sample[f'{key}_pos'] = co[verts].astype(np.float32)
    sample[f'{key}_nrm'] = nrm[verts].astype(np.float32)
    sample[f'{key}_tile'] = tile.astype(np.int8)
    for a in me.attributes:
        if a.name.startswith('fe_') and a.domain == 'POINT' and a.data_type == 'FLOAT':
            vals = np.empty(len(me.vertices), np.float32); a.data.foreach_get('value', vals)
            sample[f'{key}_{a.name}'] = vals[verts]
    report[o.name] = {'triangles': len(tris), 'tiles': sorted(set(int(t) for t in tile))}
    assert uvs.min() >= 0 and uvs.max() <= 1, o.name
    assert 'numerals' not in {C.ATLAS_TILES[t] for t in tile}, o.name
sample['objects'] = np.array(json.dumps([C.sample_key(o.name) for o in objs]))
sample['landmarks'] = np.array(json.dumps(landmarks))
np.savez_compressed(C.OUT / 'surface-sample.npz', **sample)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(C.OUT / 'uv.blend'))
print('UV_BUILT', json.dumps(report), flush=True)
