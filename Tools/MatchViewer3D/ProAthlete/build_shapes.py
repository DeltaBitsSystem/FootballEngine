"""Step 8: the pack's shape file. Every athlete gets a body and a face of his own from it.

FE_ASSET_ROOT=<checkout> python3 Tools/MatchViewer3D/ProAthlete/build_shapes.py
Reads shapes/*.npz (build_body.py, one per side of an axis) and player.glb; writes player-shapes.bin and the manifest's
"shapes" entry. The base body carries the motion, the contacts and the draped kit; the file holds, for every vertex the
game draws, how far each axis moves it. Clothes, hair and beards take the movement of the skin they lie over.

It also solves the population chart: the axis weights that give a body of a given mass and muscularity the girths of
real professional players (physique.py), so the runtime only interpolates.
"""
import hashlib, importlib.util, json, multiprocessing, os, struct, sys
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from pathlib import Path

os.environ.setdefault('OPENBLAS_NUM_THREADS', '1')
import numpy as np

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).parent))
import common as C
import physique
from shape_space import SIDES, ShapeSpace
from tape import Tape

# Offsets smaller than this are not worth a record: a twentieth of a millimetre.
NOTHING = 5e-5
# How far, in metres, two vertices driven by entirely different bones are kept apart when a garment looks for the skin
# under it: a sleeve must follow the arm even where the chest is nearer.
BONE_DISTANCE = .12
# Per layer: how far around it a point of cloth or hair feels the body, in metres, and the share of a shrinking body it
# does not follow. A shirt hangs from a thin man; a sock grips and a haircut stays on the scalp.
RESTS, HANGS = 1.38, 1.26  # metres up the body where cloth lies on it, and below which it hangs
LAYERS = {'FE Jersey': (.034, .25), 'FE Shorts': (.022, .25), 'FE Sleeve long': (.016, .15), 'FE Socks': (.012, 0.)}
HAIR_LAYER = (.010, 0.)
MASSES = [52, 58, 64, 70, 76, 82, 88, 94, 101, 110]
MUSCULARITY = [-1.0, 0.0, 1.0]
# A head grows with about the cube root of stature, not in step with it.
HEAD_EXPONENT = -.65


def glb(path):
    data = path.read_bytes()
    size = struct.unpack_from('<I', data, 12)[0]
    doc, body = json.loads(data[20:20 + size]), data[28 + size:]
    kinds = {5121: 'u1', 5123: '<u2', 5125: '<u4', 5126: '<f4'}
    width = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}

    def read(index):
        a = doc['accessors'][index]
        view = doc['bufferViews'][a['bufferView']]
        assert 'byteStride' not in view
        dtype, k = np.dtype(kinds[a['componentType']]), width[a['type']]
        return np.frombuffer(body, dtype, a['count'] * k, view.get('byteOffset', 0) + a.get('byteOffset', 0)).reshape(-1, k)
    return doc, read


def nearest(points, query, k):
    """Distances and indices of the k nearest points, by brute force in slices."""
    points, query = points.astype(np.float32), query.astype(np.float32)
    length = (points ** 2).sum(1)
    found, distance = np.empty((len(query), k), int), np.empty((len(query), k))
    for i in range(0, len(query), 1024):
        q = query[i:i + 1024]
        d = length - 2 * q @ points.T
        near = np.argpartition(d, k - 1, axis=1)[:, :k]
        found[i:i + 1024] = near
        distance[i:i + 1024] = np.linalg.norm(points[near] - q[:, None], axis=2)
    return distance, found


def spread(values, points, query, radius, k=96):
    """Gaussian average of `values` around each query point: one smooth field, so every layer of cloth that lies over
    the same skin moves the same way whatever mesh it belongs to."""
    k = min(k, len(points))
    distance, near = nearest(points, query, k)
    share = np.exp(-(distance ** 2 - distance.min(1, keepdims=True) ** 2) / (2 * radius ** 2))
    share /= share.sum(1, keepdims=True)
    out = np.empty((len(query),) + values.shape[1:])
    for i in range(0, len(query), 1024):
        out[i:i + 1024] = np.einsum('vk,vk...->v...', share[i:i + 1024], values[near[i:i + 1024]])
    return out, near


def covering(skin, normals, points, radius, slack):
    """What a layer over the skin does as the skin moves. It follows a smoothed movement, never falls behind the skin
    it covers (which is what lets flesh through), and gives up only part of the way when the body under it shrinks."""
    smooth, near = spread(skin, points, points, radius)
    outward = np.einsum('vsc,vc->vs', smooth, normals)
    # A shirt rests on the shoulders and hangs from them: left wide up there it stood off a thin man like pads.
    hangs = slack * np.clip((RESTS - points[:, 2]) / (RESTS - HANGS), 0, 1)
    smooth += (hangs[:, None] * np.maximum(-outward, 0))[:, :, None] * normals[:, None]
    behind = np.maximum(np.einsum('vsc,vc->vs', skin - smooth, normals), 0)
    # The worst shortfall nearby, not the local one: the cloth is far coarser than the skin and bridges it.
    behind = behind[near[:, :24]].max(1)
    behind = spread(behind, points, points, radius / 2)[0]
    return smooth + behind[:, :, None] * normals[:, None]


def chain(task):
    """Solves neighbouring masses in turn, each from the last answer, so the chart has no jumps between its nodes."""
    space, tape, muscularity, masses = task
    w, out = None, []
    for mass in masses:
        w = physique.solve(space, tape, mass, muscularity, start=w, rounds=6 if w is None else 4)
        out.append((mass, muscularity, w, tape.measure(*space.body(w))))
    return out


def make_pool(workers):
    if 'fork' in multiprocessing.get_all_start_methods():
        return ProcessPoolExecutor(workers, mp_context=multiprocessing.get_context('fork'))
    return ThreadPoolExecutor(workers)


def population(space, tape):
    """The solved chart. It takes most of a minute, so it is kept beside the shapes until a body or a target changes."""
    here = Path(__file__).parent
    inputs = [here / n for n in ('physique.py', 'shape_space.py', 'tape.py', 'shapes.json')] + sorted((C.OUT / 'shapes').glob('*.npz'))
    key = hashlib.sha256(json.dumps([MASSES, MUSCULARITY]).encode() + b''.join(hashlib.sha256(p.read_bytes()).digest() for p in inputs)).hexdigest()
    kept = C.OUT / 'shapes' / 'chart.json'
    if not kept.exists() or json.loads(kept.read_text())['key'] != key:
        middle = len(MASSES) // 2 - 1
        tasks = [(space, tape, u, part) for u in MUSCULARITY for part in (MASSES[middle:], MASSES[middle::-1])]
        with make_pool(6) as pool:
            rows = [[m, u, w.tolist(), {k: float(v) for k, v in measured.items()}] for part in pool.map(chain, tasks) for m, u, w, measured in part]
        kept.write_text(json.dumps({'key': key, 'rows': rows}))
    chart, tapes = {}, {}
    for mass, u, w, measured in json.loads(kept.read_text())['rows']:
        chart.setdefault((mass, u), np.array(w))
        tapes.setdefault((mass, u), measured)
    return chart, tapes


def main():
    space = ShapeSpace(C.OUT / 'shapes')
    recipe = json.loads(Path(__file__).with_name('shapes.json').read_text())
    tape = Tape(space.V, space.triangles, space.weights, space.groups, space.bones)
    sides = len(space.axes) * 2

    chart, tapes = population(space, tape)
    error = {k: max(abs(tapes[m, u][k] - physique.targets(m, u)[k]) for m in MASSES if 64 <= m <= 94 for u in MUSCULARITY)
             for k in physique.SLACK}

    # What a side adds to the volume, so a player's own proportions can be paid for in weight and he keeps his mass.
    volume = lambda w: tape.volume(space.body(w)[0])
    basis = lambda a, x: np.eye(len(space.axes))[a] * x
    slopes = []
    for a in range(len(space.axes)):
        centre = chart[76, 0.0].copy()
        centre[a] = 0
        slopes.append([(volume(centre + basis(a, x)) - volume(centre)) / .5 for x in (-.5, .5)])

    doc, read = glb(C.OUT / 'player.glb')
    joint_names = [doc['nodes'][n]['name'] for n in doc['skins'][0]['joints']]
    order = [space.bones.index(name) for name in joint_names]
    # glTF is y-up with the face to +z; Blender is z-up with the face to -y.
    to_gltf = lambda v: np.stack([v[..., 0], v[..., 2], -v[..., 1]], -1)
    from_gltf = lambda v: np.stack([v[..., 0], -v[..., 2], v[..., 1]], -1)
    column = [joint_names.index(g) for g in space.groups if g in joint_names]
    skin_weights = np.zeros((len(space.V), len(joint_names)))
    skin_weights[:, column] = space.weights[:, [i for i, g in enumerate(space.groups) if g in joint_names]]
    flesh = np.c_[space.V, skin_weights * BONE_DISTANCE]
    skin_offsets = np.moveaxis(space.skin.reshape(sides, len(space.V), 3), 0, 1)
    eye_offsets = np.moveaxis(space.eye.reshape(sides, len(space.eyes), 3), 0, 1)

    face = np.cross(space.V[space.triangles[:, 1]] - space.V[space.triangles[:, 0]], space.V[space.triangles[:, 2]] - space.V[space.triangles[:, 0]])
    skin_normals = np.zeros_like(space.V)
    np.add.at(skin_normals, space.triangles, face[:, None])
    skin_normals /= np.maximum(np.linalg.norm(skin_normals, axis=1, keepdims=True), 1e-12)

    fork = lambda: make_pool(5)
    layers = sorted({*LAYERS.values(), HAIR_LAYER})
    with fork() as pool:
        solved = pool.map(covering, *zip(*[(skin_offsets, skin_normals, flesh, *layer) for layer in layers]))
        covers = dict(zip(layers, solved))

    blocks, queries, first = [], [], 0
    pool = fork()
    for node in doc['nodes']:
        if 'mesh' not in node:
            continue
        for p, primitive in enumerate(doc['meshes'][node['mesh']]['primitives']):
            at = primitive['attributes']
            positions = from_gltf(read(at['POSITION']).astype(float))
            joints, weights = read(at['JOINTS_0']), read(at['WEIGHTS_0']).astype(float)
            name, count = node['name'], len(positions)
            if name == 'FE Boots':
                offsets = np.zeros((count, sides, 3))
            elif name == 'FE Eyes':
                offsets = eye_offsets[nearest(space.eyes, positions, 1)[1][:, 0]]
            else:
                bones = np.zeros((count, len(joint_names)))
                np.add.at(bones, (np.arange(count)[:, None], joints), weights)
                query = np.c_[positions, bones * BONE_DISTANCE]
                if name == 'FE Skin':
                    distance, near = nearest(flesh, query, 6)
                    share = 1 / (distance ** 2 + .0005 ** 2)
                    offsets = np.einsum('vk,vksc->vsc', share / share.sum(1, keepdims=True), skin_offsets[near])
                else:
                    layer = LAYERS.get(name, HAIR_LAYER)
                    offsets = pool.submit(spread, covers[layer], flesh, query, layer[0])
            blocks.append({'node': name, 'primitive': p, 'first': first, 'count': count})
            queries.append(offsets)
            first += count
    offsets = np.concatenate([to_gltf(q if isinstance(q, np.ndarray) else q.result()[0]) for q in queries])
    pool.shutdown()

    payload, table = bytearray(), []
    for a, axis in enumerate(space.axes):
        entry = {'id': axis, 'variation': recipe['variation'][axis]}
        for s, side in enumerate(SIDES):
            d = offsets[:, 2 * a + s]
            moved = np.flatnonzero(np.linalg.norm(d, axis=1) > NOTHING)
            scale = float(np.abs(d).max() / 32767) if len(moved) else 1.0
            # Each record counts from the one before; insert zero-delta bridge steps when a still gap spans >= 65536 verts.
            rec_list = []
            prev = 0
            for v in moved:
                gap = int(v) - prev
                while gap >= 65536:
                    rec_list.append((65535, (0, 0, 0)))
                    prev += 65535
                    gap -= 65535
                q = np.round(d[v] / scale).astype(np.int16)
                rec_list.append((gap, (int(q[0]), int(q[1]), int(q[2]))))
                prev = int(v)
            records = np.array(rec_list, dtype=[('v', '<u2'), ('d', '<i2', 3)]) if rec_list else np.empty(0, dtype=[('v', '<u2'), ('d', '<i2', 3)])
            entry[side] = {'offset': len(payload), 'count': len(records), 'scale': scale,
                           'joints': np.round(to_gltf(space.joint[a, s][order]), 6).tolist(),
                           'litres': round(slopes[a][s], 4)}
            payload += records.tobytes()
        table.append(entry)
    (C.OUT / 'player-shapes.bin').write_bytes(payload)

    head = tape.measure(*space.body(basis(space.axes.index('headSize'), 1)))['headHeight']
    unit = head / tape.measure(space.V, space.J)['headHeight'] - 1
    manifest_path = C.OUT / 'player-motion.json'
    manifest = json.loads(manifest_path.read_text())
    manifest['shapes'] = {
        'file': 'player-shapes.bin', 'sha256': hashlib.sha256(payload).hexdigest(), 'vertices': len(offsets),
        'blocks': blocks, 'joints': joint_names, 'axes': table,
        'litres': round(float(tape.volume(space.V)), 3), 'headExponent': HEAD_EXPONENT, 'headPerUnit': round(unit, 5), 'density': physique.DENSITY,
        'chart': {'masses': MASSES, 'muscularity': MUSCULARITY, 'axes': physique.AXES,
                  'weights': [[[round(float(chart[m, u][space.axes.index(x)]), 4) for x in physique.AXES] for u in MUSCULARITY]
                              for m in MASSES]},
    }
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + '\n')
    report = {'worstErrorBetween64And94Kg': {k: round(v, 2) for k, v in error.items()},
              'measures': [{'mass': m, 'muscularity': u, **{k: round(v, 1) for k, v in tapes[m, u].items()}} for m in MASSES for u in MUSCULARITY]}
    (C.OUT / 'shapes-report.json').write_text(json.dumps(report, indent=1))
    print('SHAPES_BUILT', json.dumps({'bytes': len(payload), 'vertices': len(offsets), **report['worstErrorBetween64And94Kg']}))


if __name__ == '__main__':
    main()
