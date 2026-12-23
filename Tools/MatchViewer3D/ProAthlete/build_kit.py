"""Step 2: original kit, boots and hair fitted to the ProAthlete body; hides fully covered skin.

blender -b --python-exit-code 1 --python Tools/MatchViewer3D/ProAthlete/build_kit.py
Reads Pro-Athlete/body.blend, writes Pro-Athlete/kit.blend. Every garment is generated here from the body surface.
"""
import importlib.util, json, math, sys
from pathlib import Path
import bpy, bmesh
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('pa_common', Path(__file__).with_name('common.py'))
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
K = json.loads(C.PARAMS_PATH.read_text())['kit']
# Cloth drape settings; absent in older parameter files, which then keep the fitted-shell garments.
CLOTH = json.loads(C.PARAMS_PATH.read_text()).get('cloth')


def smooth01(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)

bpy.ops.wm.open_mainfile(filepath=str(C.OUT / 'body.blend'))
rig = bpy.data.objects['FINAL_Rig']
skin = bpy.data.objects['FE Skin']
B = rig.data.bones
report = {}

ARM = ('upper_arm', 'forearm', 'hand', 'elbow_support') + tuple(f'{f}_0{i}' for f in C.FINGERS for i in (1, 2, 3))
LEG = ('thigh', 'shin', 'foot', 'toe', 'knee_support')


def weights_of(obj):
    names = {g.index: g.name for g in obj.vertex_groups}
    return [{names[g.group]: g.weight for g in v.groups} for v in obj.data.vertices]


def chain(w, parts, side):
    return sum(w.get(f'{p}.{side}', 0) for p in parts)


def duplicate(name):
    data = skin.data.copy(); data.name = name + ' Mesh'
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    # Mesh data stores weights by group index; the copy needs the same names in the same order.
    for g in skin.vertex_groups:
        obj.vertex_groups.new(name=g.name)
    obj.parent = rig
    data.materials.clear()
    return obj


def cut(bm, co, no, keep_vert=None):
    """Remove the side of a plane that `no` points to; `keep_vert` limits which geometry the plane may touch."""
    deform = bm.verts.layers.deform.active
    verts = [v for v in bm.verts if keep_vert is None or keep_vert(v, deform)]
    vs = set(verts)
    edges = [e for e in bm.edges if all(v in vs for v in e.verts)]
    faces = [f for f in bm.faces if all(v in vs for v in f.verts)]
    bmesh.ops.bisect_plane(bm, geom=verts + edges + faces, dist=1e-6, plane_co=co, plane_no=no, clear_outer=True)


def longest(bm):
    return max((e.calc_length() for e in bm.edges), default=0.0)


def keep_largest(bm, count=1, seeds=None):
    bm.verts.ensure_lookup_table()
    seen, parts = set(), []
    for v in bm.verts:
        if v in seen:
            continue
        stack, part = [v], []
        seen.add(v)
        while stack:
            x = stack.pop(); part.append(x)
            for e in x.link_edges:
                o = e.other_vert(x)
                if o not in seen:
                    seen.add(o); stack.append(o)
        parts.append(part)
    if seeds:
        # Dense faces outnumber larger regions, so a garment is chosen by the anatomy it must contain.
        chosen = [min(parts, key=lambda part: min((v.co - s).length for v in part)) for s in seeds]
        parts = chosen + [p for p in parts if not any(p is c for c in chosen)]
        count = len(chosen)
    else:
        parts.sort(key=len, reverse=True)
    for part in parts[count:]:
        bmesh.ops.delete(bm, geom=part, context='VERTS')


def relax(bm, iterations, factor, boundary_factor=None, pin=lambda v: False):
    """Laplacian relaxation removes muscular relief that cloth bridges; boundary loops relax along themselves."""
    for _ in range(iterations):
        new = {}
        for v in bm.verts:
            if pin(v):
                continue
            if v.is_boundary:
                if boundary_factor is None:
                    continue
                n = [e.other_vert(v) for e in v.link_edges if e.is_boundary]
                # A cut that grazes a vertex can join two unrelated loops at it; averaging across them throws
                # the vertex across the garment, so only short, same-loop neighbours are trusted.
                if len(n) == 2 and all((o.co - v.co).length < .05 for o in n):
                    new[v] = v.co.lerp((n[0].co + n[1].co) / 2, boundary_factor)
                continue
            n = [e.other_vert(v) for e in v.link_edges]
            if n:
                avg = sum((o.co for o in n), Vector()) / len(n)
                new[v] = v.co.lerp(avg, factor)
        for v, p in new.items():
            v.co = p
        bm.normal_update()


SKIN_BVH = None


def skin_bvh():
    global SKIN_BVH
    if SKIN_BVH is None:
        SKIN_BVH = BVHTree.FromPolygons([v.co.copy() for v in skin.data.vertices], [tuple(p.vertices) for p in skin.data.polygons])
    return SKIN_BVH


LIMB_BVH = None


def limb_bvh():
    """The skin a sleeve wraps and the skin the rest of the shirt wraps, apart. Where the arm hangs against the ribs the
    nearest skin to a sleeve's inner side is the chest, and clearing that threw the sleeve through the torso."""
    global LIMB_BVH
    if LIMB_BVH is None:
        arms = {gid[n] for s in C.SIDES for n in [f'{p}.{s}' for p in ARM] + [f'axilla_support.{s}'] if n in gid}
        share = [sum(g.weight for g in v.groups if g.group in arms) for v in skin.data.vertices]
        points = [v.co.copy() for v in skin.data.vertices]
        faces = [tuple(p.vertices) for p in skin.data.polygons]
        LIMB_BVH = (arms,
                    BVHTree.FromPolygons(points, [f for f in faces if min(share[i] for i in f) > .25]),
                    BVHTree.FromPolygons(points, [f for f in faces if max(share[i] for i in f) < .75]))
    return LIMB_BVH


def clear_skin(bm, gap, bvh=None, sleeved=False):
    """Push every garment vertex out of the body (or an inner layer) by at least `gap`, along its nearest normal. A
    `sleeved` garment clears its sleeves against the arms and the rest against the trunk."""
    whole = bvh or skin_bvh()
    deform = bm.verts.layers.deform.active
    worst = 0.0
    for v in bm.verts:
        bvh = whole
        if sleeved:
            arms, arm_tree, trunk_tree = limb_bvh()
            share = sum(w for g, w in v[deform].items() if g in arms)
            bvh = arm_tree if share > .6 else trunk_tree if share < .3 else whole
        hit, normal, _, dist = bvh.find_nearest(v.co)
        if hit is None:
            continue
        signed = (v.co - hit).dot(normal)
        if signed < gap:
            worst = max(worst, gap - signed)
            v.co = hit + normal * gap + (v.co - hit - normal * signed)
    return worst


def repair_sunk(bm, limit, gap):
    """Rebuild drape vertices the solver left deep inside the body from their neighbours.

    The cloth solver is not reproducible: on some runs a vertex ends a few centimetres inside the torso, and pushing
    it out along the nearest normal throws it to the far side of the body (a torn edge). Vertices needing more
    than `limit` of push are filled in from the surrounding cloth instead."""
    bvh = skin_bvh()
    bad = set()
    for v in bm.verts:
        hit, normal, _, _ = bvh.find_nearest(v.co)
        if hit is not None and gap - (v.co - hit).dot(normal) > limit:
            bad.add(v)
    for _ in range(20):
        for v in bad:
            nb = [e.other_vert(v).co for e in v.link_edges]
            if nb:
                v.co = sum(nb, Vector()) / len(nb)
    return len(bad)


def smooth_weights(bm, rounds, region=lambda v: True):
    """Averages the bones of neighbouring points, so a sheet bends over a span instead of at one edge loop."""
    deform = bm.verts.layers.deform.active
    for _ in range(rounds):
        new = {}
        for v in bm.verts:
            if not region(v):
                continue
            acc = dict(v[deform].items())
            for e in v.link_edges:
                for g, w in e.other_vert(v)[deform].items():
                    acc[g] = acc.get(g, 0.0) + w
            new[v] = acc
        for v, ws in new.items():
            for g in list(v[deform].keys()):
                del v[deform][g]
            top = sorted(ws.items(), key=lambda t: -t[1])[:4]
            total = sum(w for _, w in top) or 1.0
            for g, w in top:
                v[deform][g] = w / total


def soften_shoulders(bm, D):
    """Garment weights over the shoulder cap: the body's weights put the deltoid on the upper arm, so a sleeve cap
    above the joint swings out and up whenever the arm hangs below the bind (shoulder-pad silhouette). Fabric over
    the acromion rests on the clavicle; upper-arm weight above the joint is handed to the clavicle and chest, then
    weights are smoothed over the surface so the transition spans the sleeve seam instead of one edge loop."""
    deform = bm.verts.layers.deform.active
    gid = {g.name: g.index for g in skin.vertex_groups}
    for s in C.SIDES:
        head = B[f'upper_arm.{s}'].head_local
        axis = (B[f'upper_arm.{s}'].tail_local - head).normalized()
        arm = [gid[f'upper_arm.{s}'], gid[f'axilla_support.{s}']]
        for v in bm.verts:
            t = (v.co - head).dot(axis)
            keep = smooth01(D['capFrom'], D['capTo'], t)
            moved = 0.0
            for g in arm:
                w = v[deform].get(g, 0.0)
                if w > 0:
                    v[deform][g] = w * keep
                    moved += w * (1 - keep)
            if moved > 0:
                for name, share in ((f'clavicle.{s}', .6), ('chest', .4)):
                    v[deform][gid[name]] = v[deform].get(gid[name], 0.0) + moved * share
    # A collar stays round the neck when the shoulders rise: held by the clavicles it was dragged into two corners.
    chest = gid['chest']
    rim = KDTree(len([v for v in bm.verts if v.is_boundary and v.co.z > D['collarAbove']]))
    for v in bm.verts:
        if v.is_boundary and v.co.z > D['collarAbove']:
            rim.insert(v.co, v.index)
    rim.balance()
    for v in bm.verts:
        near = 1 - smooth01(D['collarHeld'], D['collarFree'], rim.find(v.co)[2])
        for g in (gid['clavicle.L'], gid['clavicle.R']):
            w = v[deform].get(g, 0.0) * near * D['collarHold']
            if w > 0:
                v[deform][g] -= w
                v[deform][chest] = v[deform].get(chest, 0.0) + w
    smooth_weights(bm, D['smooth'])


def smooth_armpits(bm, reach, rounds):
    """Lays the cloth under each arm in one smooth sheet. Pressed between the hanging arm and the ribs it was left
    crumpled, and the crumple opened into facets as soon as the arm rose. It runs last and does not clear the skin
    again: that skin is covered, and the renderer keeps it behind the cloth."""
    for s in C.SIDES:
        arm = B[f'upper_arm.{s}']
        axis = (arm.tail_local - arm.head_local).normalized()
        pit = arm.head_local + axis * reach * .6 - Vector((0, 0, reach * .8))
        share = {v: 1 - smooth01(reach * .5, reach, (v.co - pit).length) for v in bm.verts}
        near = [v for v, w in share.items() if w > 0 and not v.is_boundary]
        for _ in range(rounds):
            moved = [(v, v.co.lerp(sum((e.other_vert(v).co for e in v.link_edges), Vector()) / len(v.link_edges), .5 * share[v]))
                     for v in near]
            for v, p in moved:
                v.co = p
    bm.normal_update()


def follow_below(bm, under, start, full, rounds):
    """Moves the cloth with the bones of the garment under it, more and more from `start` down to `full`. Two layers
    that share their weights where they overlap bend together, so a raised thigh lifts the hem instead of coming
    out through it."""
    deform = bm.verts.layers.deform.active
    gid = {g.name: g.index for g in skin.vertex_groups}
    weights = weights_of(under)
    tree = KDTree(len(weights))
    for v in under.data.vertices:
        tree.insert(v.co, v.index)
    tree.balance()
    for v in bm.verts:
        share = smooth01(start, full, v.co.z) if v.co.z < start else 0.0
        if share <= 0:
            continue
        mixed = {g: w * (1 - share) for g, w in v[deform].items()}
        near = tree.find_n(v.co, 6)
        pull = [1 / (d + .004) for _, _, d in near]
        for (_, i, _), p in zip(near, pull):
            for name, w in weights[i].items():
                mixed[gid[name]] = mixed.get(gid[name], 0.0) + share * w * p / sum(pull)
        for g in list(v[deform].keys()):
            del v[deform][g]
        top = sorted(mixed.items(), key=lambda t: -t[1])[:4]
        total = sum(w for _, w in top)
        for g, w in top:
            v[deform][g] = w / total
    # Shorts part between the legs and a shirt does not: its hem slopes from the raised thigh to the other.
    smooth_weights(bm, rounds, lambda v: v.co.z < start)


OPENINGS = {}
OPENING_LOOPS = {}


def carry_to_hi(hi, before, bm):
    """Apply the base mesh's post-drape corrections to the high-resolution drape the fold normals are baked from.

    Without this the bake records the buckles and body relief the base mesh no longer has, and paints them back
    on as shading. Originals keep their indices in the subdivided copy, and every new vertex halves an edge between two
    of them: it takes the mean of their corrections. The nearest originals in space can belong to the other side of a
    sleeve or to the other leg, which tore the baked cloth there."""
    bm.verts.ensure_lookup_table()
    delta = [bm.verts[i].co - before[i] for i in range(len(before))]
    ends = {}
    for e in hi.data.edges:
        a, b = e.vertices
        if (a < len(before)) != (b < len(before)):
            ends.setdefault(max(a, b), []).append(min(a, b))
    for v in hi.data.vertices:
        if v.index < len(before):
            v.co += delta[v.index]
        elif v.index in ends:
            v.co += sum((delta[i] for i in ends[v.index]), Vector()) / len(ends[v.index])
    hi.data.update()


def finish(obj, bm, material, thickness, rim_material=None):
    bm.normal_update()
    # Openings are recorded before solidify closes them; hiding covered skin keeps the body visible near them.
    OPENINGS[obj.name] = [v.co.copy() for v in bm.verts if v.is_boundary]
    # Distance to the nearest opening and that opening's lateral offset let the painter place hem stitching and
    # sleeve cuffs on the real edges, whatever the cut; solidify copies both onto the inner wall.
    loops = boundary_loops(bm)
    edge_pts = [(v.co.copy(), abs(sum(u.co.x for u in l) / len(l))) for l in loops for v in l]
    if edge_pts:
        kd = KDTree(len(edge_pts))
        for i, (co, _) in enumerate(edge_pts):
            kd.insert(co, i)
        kd.balance()
        OPENING_LOOPS[obj.name] = [{'lateral': abs(sum(u.co.x for u in l) / len(l)),
                                    'points': [tuple(round(c, 5) for c in u.co) for u in l]} for l in loops]
        dist = bm.verts.layers.float.new('fe_edge_dist'); lat = bm.verts.layers.float.new('fe_edge_lateral')
        # Sleeve fabric is told apart by its skinning: torso cloth beside the armpit is as close to the sleeve opening
        # as the cuff is, and painting by distance alone put cuff colour on the flank.
        sleeve_layer = bm.verts.layers.float.new('fe_sleeve')
        dl = bm.verts.layers.deform.active
        arm_ids = {gid[f'{p}.{s_}'] for p in ARM for s_ in C.SIDES if f'{p}.{s_}' in gid}
        if dl is not None:
            for v in bm.verts:
                v[sleeve_layer] = sum(w for g, w in v[dl].items() if g in arm_ids)
        for v in bm.verts:
            _, i, d = kd.find(v.co)
            v[dist], v[lat] = d, edge_pts[i][1]
    bm.to_mesh(obj.data); bm.free()
    obj.data.update()
    for p in obj.data.polygons:
        p.use_smooth = True
    obj.data.materials.append(MATS[material])
    if rim_material:
        obj.data.materials.append(MATS[rim_material])
    bpy.context.view_layer.objects.active = obj
    sol = obj.modifiers.new('cloth thickness', 'SOLIDIFY')
    sol.thickness, sol.offset, sol.use_rim = thickness, -1.0, True
    # Even offset scales by 1/cos of the fold angle and, even clamped, threw a draped crease vertex 0.4 m; at a
    # 1-2 mm fabric thickness the plain normal offset is visually identical and cannot explode.
    sol.use_even_offset = False
    sol.use_quality_normals = True
    sol.thickness_clamp = 1.0
    if rim_material:
        sol.material_offset_rim = 1
    # The inner wall is flagged so trims painted on the outside (sleeve cuffs) do not show through the opening.
    inner = obj.vertex_groups.new(name='fe_inner_group')
    sol.shell_vertex_group = inner.name
    with bpy.context.temp_override(object=obj, active_object=obj):
        bpy.ops.object.modifier_apply(modifier=sol.name)
    if rim_material and obj.name == 'FE Jersey':
        # Solidify gives every opening's rim the trim material; only the collar is a trim band. The sleeve and hem
        # rims take the shirt colour, or a white sliver showed at the underarm.
        for p in obj.data.polygons:
            if p.material_index == 1 and not (p.center.z > K['jerseyHemZ'] + .3 and abs(p.center.x) < .16):
                p.material_index = 0
    inner = obj.vertex_groups['fe_inner_group']
    flag = obj.data.attributes.new('fe_inner', 'FLOAT', 'POINT')
    for v in obj.data.vertices:
        flag.data[v.index].value = max((g.weight for g in v.groups if g.group == inner.index), default=0.0)
    obj.vertex_groups.remove(inner)
    # Cloth under a millimetre thick ends in a cut, not a bend. Sharing its shading with the rim rounded every hem over
    # like a padded tube, and the whole kit read as armour.
    walls = [f.value for f in flag.data]
    rims = {}
    for p in obj.data.polygons:
        sides = [walls[i] > .5 for i in p.vertices]
        rim = any(sides) and not all(sides)
        for key in p.edge_keys:
            rims.setdefault(key, set()).add(rim)
    for e in obj.data.edges:
        e.use_edge_sharp = len(rims.get(e.key, ())) == 2
    arm = obj.modifiers.new('Runtime skin', 'ARMATURE'); arm.object = rig
    obj.parent = rig


COLLIDERS = []


def collider(obj, outer):
    """Make `obj` a cloth collider; garments drape over the body and over the layers already built."""
    mod = obj.modifiers.new('cloth collision', 'COLLISION')
    obj.collision.thickness_outer = outer
    obj.collision.thickness_inner = .002
    COLLIDERS.append((obj, mod))


def drape(name, bm, pin, D, prepare=None):
    """Settle a garment shell under gravity on the body with Blender cloth, then return its high-resolution drape.

    The shell from the body surface fits like paint; real kit fabric hangs from the shoulders and waistband and folds
    where it has slack. The simulation runs on a once-subdivided copy so folds have vertices to form on; the runtime
    mesh keeps the base topology and takes the simulated position of each original vertex (bmesh subdivision appends
    new vertices, so originals keep their indices). Folds finer than the base edges reach the game through the
    normal map baked from the returned high-resolution object.
    """
    bm.verts.ensure_lookup_table()
    base_count = len(bm.verts)
    hi_bm = bm.copy()
    for v in hi_bm.verts:
        v.co += v.normal * D['inflate']
    bmesh.ops.subdivide_edges(hi_bm, edges=list(hi_bm.edges), cuts=1, use_grid_fill=True)
    if prepare:
        for v in hi_bm.verts:
            prepare(v.co)
    me = bpy.data.meshes.new('HI ' + name + ' Mesh')
    hi_bm.to_mesh(me); hi_bm.free()
    hi = bpy.data.objects.new('HI ' + name, me)
    bpy.context.scene.collection.objects.link(hi)
    group = hi.vertex_groups.new(name='fe_pin')
    for v in me.vertices:
        w = pin(v.co)
        if w > 0:
            group.add([v.index], min(1.0, w), 'REPLACE')
    cloth = hi.modifiers.new('drape', 'CLOTH')
    s = cloth.settings
    s.quality = D['quality']
    # Blender's cloth mass is per vertex. A garment's real weight spread over this many vertices makes the solver
    # chaotic (it exploded at the armpits), so the mass is heavier and the springs stiffer in proportion: the drape
    # depends on their ratio, which keeps the measured stretch under gravity below 1 mm.
    s.mass = D['massPerVertex']
    s.tension_stiffness = s.compression_stiffness = D['tension']
    s.shear_stiffness = D['shear']
    s.bending_stiffness = D['bending']
    s.air_damping = D['air']
    s.vertex_group_mass = 'fe_pin'
    s.pin_stiffness = 1.0
    s.shrink_min = D.get('shrink', 0.0)
    cs = cloth.collision_settings
    cs.use_collision = True
    cs.distance_min = D['gap']
    cs.use_self_collision = False
    scene = bpy.context.scene
    scene.frame_start, scene.frame_end = 1, D['frames']
    cloth.point_cache.frame_start, cloth.point_cache.frame_end = 1, D['frames']
    for f in range(1, D['frames'] + 1):
        scene.frame_set(f)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = hi.evaluated_get(dg).data
    settled = [v.co.copy() for v in ev.vertices]
    hi.modifiers.remove(cloth)
    for v, co in zip(me.vertices, settled):
        v.co = co
    me.update()
    scene.frame_set(1)
    moved, where = 0.0, None
    for i, v in enumerate(bm.verts):
        d = (settled[i] - v.co).length
        if d > moved:
            moved, where = d, tuple(round(c, 3) for c in v.co)
        v.co = settled[i]
    report[f'{name}DrapeWorstAt'] = where
    bm.normal_update()
    hi.hide_render = True
    hi.hide_set(True)
    for p in me.polygons:
        p.use_smooth = True
    return hi, moved


def sleeve_tube(bm, side, J):
    """Hang a short sleeve from the shoulder: thin cloth lies on the deltoid and falls straight from its widest point.

    Around the upper-arm axis, each direction keeps the furthest the arm has reached between the shoulder and there,
    less a little for cloth that leans back in, plus a standoff that grows toward the cuff. The shoulder end blends
    back to the drape so the seam stays continuous. The opening is then refit to a smooth curve so the cuff painted
    from it has a constant width."""
    deform = bm.verts.layers.deform.active
    head = B[f'upper_arm.{side}'].head_local
    axis = (B[f'upper_arm.{side}'].tail_local - head).normalized()
    ref = axis.orthogonal().normalized(); ref2 = axis.cross(ref)
    arm = [f'{p}.{side}' for p in ARM] + [f'axilla_support.{side}']
    names = {gid[n] for n in arm if n in gid}
    sel = [v for v in bm.verts if sum(w for g, w in v[deform].items() if g in names) > .5 and (v.co - head).dot(axis) > 0]
    if not sel:
        return 0
    t_end = max((v.co - head).dot(axis) for v in sel)
    around, step = 48, .01
    rows = int(t_end / step) + 2
    reach = np.zeros((rows, around))
    tree = limb_bvh()[1]
    for k in range(rows):
        foot = head + axis * (k * step)
        for a in range(around):
            t = 2 * math.pi * a / around
            hit = tree.ray_cast(foot, ref * math.cos(t) + ref2 * math.sin(t))
            reach[k, a] = (hit[0] - foot).length if hit[0] is not None else 0
        # Toward the trunk there is no arm to find: the opening is bridged from the sides that have one.
        known = reach[k] > 0
        if known.any():
            reach[k] = np.where(known, np.minimum(reach[k], np.median(reach[k][known]) * 1.5), 0)
            reach[k] = np.where(known, reach[k], np.interp(np.arange(around), np.nonzero(known)[0], reach[k][known], period=around))
    for k in range(1, rows):
        reach[k] = np.maximum(reach[k], reach[k - 1] - J['sleeveLean'] * step)
    for _ in range(2):
        reach = (np.roll(reach, 1, 1) + 2 * reach + np.roll(reach, -1, 1)) / 4
    moved = 0
    for v in sel:
        t = (v.co - head).dot(axis)
        foot = head + axis * t
        radial = v.co - foot
        r = radial.length
        if r < 1e-6:
            continue
        a = (math.atan2(radial.dot(ref2), radial.dot(ref)) / (2 * math.pi) * around) % around
        k = min(t / step, rows - 1.001)
        k0, a0 = int(k), int(a) % around
        fk, fa = k - k0, a - int(a)
        a1 = (a0 + 1) % around
        fall = ((reach[k0, a0] * (1 - fa) + reach[k0, a1] * fa) * (1 - fk)
                + (reach[k0 + 1, a0] * (1 - fa) + reach[k0 + 1, a1] * fa) * fk)
        down = min(1.0, t / t_end)
        target = fall + J['sleeveFloor'][0] + (J['sleeveFloor'][1] - J['sleeveFloor'][0]) * down
        r_new = r + (target - r) * smooth01(0.0, J['sleeveBlend'], down)
        moved += int(abs(r_new - r) > 1e-5)
        v.co = foot + radial * (r_new / r)
    # The opening loop of this sleeve: boundary vertices in the selection near the cuff.
    loop = [v for v in sel if v.is_boundary and (v.co - head).dot(axis) > t_end - .04]
    if len(loop) > 8:
        c = sum((v.co for v in loop), Vector()) / len(loop)
        ang = np.array([math.atan2((v.co - c).dot(ref2), (v.co - c).dot(ref)) for v in loop])
        rad = np.array([((v.co - c) - axis * (v.co - c).dot(axis)).length for v in loop])
        ax = np.array([(v.co - c).dot(axis) for v in loop])
        basis = np.stack([np.ones_like(ang)] + [f(k * ang) for k in range(1, 4) for f in (np.cos, np.sin)], 1)
        fr = basis @ np.linalg.lstsq(basis, rad, rcond=None)[0]
        fa = basis @ np.linalg.lstsq(basis, ax, rcond=None)[0]
        for v, a, rr, aa in zip(loop, ang, fr, fa):
            v.co = c + axis * aa + (ref * math.cos(a) + ref2 * math.sin(a)) * rr
    bm.normal_update()
    return moved


def hang_straight(bm, axis_xy, z_from, z_to, span, select):
    """An untucked shirt hangs in a straight line from the chest and shoulder blades to the widest point under its hem.
    `span` is how far the cloth keeps to that line over the hollow of the waist, 0 to 1."""
    cx, cy = axis_xy
    bins, rows = 96, 24
    r = np.zeros((rows + 1, bins))
    pts = []
    for v in bm.verts:
        depth = (z_from - v.co.z) / (z_from - z_to)
        if not select(v) or not -.12 < depth < 1.1:
            continue
        a = (math.atan2(v.co.x - cx, -(v.co.y - cy)) + math.pi) / (2 * math.pi) * bins % bins
        d = math.hypot(v.co.x - cx, v.co.y - cy)
        k = min(rows, max(0, round(depth * rows)))
        r[k, int(a) % bins] = max(r[k, int(a) % bins], d)
        pts.append((v, max(0., min(1., depth)), a, d))
    for end in (0, rows):
        ring = r[max(0, end - 2):end + 1].max(0) if end else r[:3].max(0)
        known = np.nonzero(ring)[0]
        ring = np.interp(np.arange(bins), known, ring[known], period=bins)
        for _ in range(6):
            ring = (np.roll(ring, 1) + 2 * ring + np.roll(ring, -1)) / 4
        r[end] = ring
    for v, depth, a, d in pts:
        if depth <= 0:
            continue
        a0, fa = int(a) % bins, a - int(a)
        a1 = (a0 + 1) % bins
        line = (r[0, a0] * (1 - fa) + r[0, a1] * fa) * (1 - depth) + (r[rows, a0] * (1 - fa) + r[rows, a1] * fa) * depth
        if line > d > 1e-6:
            f = (d + (line - d) * span) / d
            v.co.x, v.co.y = cx + (v.co.x - cx) * f, cy + (v.co.y - cy) * f


def hang_free(bm, axis_xy, rest, z_from, z_to, flute, select):
    """Cloth that has left the body: below `z_from` it falls from a ring of radii `rest`, given per direction, and by
    `z_to` it follows nothing but that ring. A few shallow waves, deeper toward the edge, are the slack in it."""
    cx, cy = axis_xy
    bins = len(rest)
    # Unrelated wave counts, so no two sides of the hem match.
    waves = lambda a: .5 * math.sin(5 * a + .7) + .3 * math.sin(8 * a + 2.1) + .2 * math.sin(13 * a + 4.4)
    for v in bm.verts:
        if not select(v) or v.co.z >= z_from:
            continue
        a = math.atan2(v.co.x - cx, -(v.co.y - cy))
        at = (a + math.pi) / (2 * math.pi) * bins % bins
        b, f = int(at) % bins, at - int(at)
        w = 1 - smooth01(z_to, z_from, v.co.z)
        r = math.hypot(v.co.x - cx, v.co.y - cy)
        if r < 1e-6:
            continue
        want = rest[b] * (1 - f) + rest[(b + 1) % bins] * f + flute * w * (1 + waves(a))
        k = (r + (want - r) * w) / r
        v.co.x, v.co.y = cx + (v.co.x - cx) * k, cy + (v.co.y - cy) * k


def widest(points, axis_xy, bins=72, smooth=6):
    """The furthest any of `points` lies from a vertical axis, per direction."""
    cx, cy = axis_xy
    ring = np.zeros(bins)
    for p in points:
        b = int((math.atan2(p.x - cx, -(p.y - cy)) + math.pi) / (2 * math.pi) * bins) % bins
        ring[b] = max(ring[b], math.hypot(p.x - cx, p.y - cy))
    known = np.nonzero(ring)[0]
    ring = np.interp(np.arange(bins), known, ring[known], period=bins)
    # Smoothing eats into the widest points, which are the ones the cloth hangs from.
    for _ in range(smooth):
        ring = np.maximum(ring, (np.roll(ring, 1) + 2 * ring + np.roll(ring, -1)) / 4)
    for _ in range(smooth):
        ring = (np.roll(ring, 1) + 2 * ring + np.roll(ring, -1)) / 4
    return ring


def bridge_front(bm, axis_xy, z_lo, z_hi, window, select, max_push):
    """Span the torso's vertical grooves the way a stretched front panel does.

    Per azimuth, the shirt radius at each height is raised to the highest radius within `window` above or below,
    so the cloth bridges from ridge to ridge (pec line, ab ridges, nipples) instead of dipping into every groove.
    Only outward moves; the result is smoothed so the envelope's plateaus do not show as facets."""
    cx, cy = axis_xy
    nb, dz = 96, .01
    nz = int((z_hi - z_lo) / dz) + 1
    r = np.zeros((nb, nz))
    pts = []
    for v in bm.verts:
        if not select(v) or not z_lo <= v.co.z <= z_hi:
            continue
        a = math.atan2(v.co.x - cx, -(v.co.y - cy))
        b = int((a + math.pi) / (2 * math.pi) * nb) % nb
        k = int((v.co.z - z_lo) / dz)
        rr = math.hypot(v.co.x - cx, v.co.y - cy)
        r[b, k] = max(r[b, k], rr)
        pts.append((v, b, k, rr))
    w = int(window / dz)
    env = np.zeros_like(r)
    for k in range(nz):
        env[:, k] = r[:, max(0, k - w):k + w + 1].max(1)
    # Hanging fabric is taut between the ridges it rests on: the profile under the pec runs straight down from the
    # apex instead of stepping into the crease below it. The upper hull of each column is that taut line; the
    # windowed max alone only shifted the crease down by the window.
    for b in range(nb):
        ks = [k for k in range(nz) if r[b, k] > 0]
        if len(ks) < 2:
            continue
        hull = []
        for k in ks:
            while len(hull) >= 2:
                (k0, r0), (k1, r1) = hull[-2], hull[-1]
                if (r1 - r0) * (k - k0) <= (r[b, k] - r0) * (k1 - k0):
                    hull.pop()
                else:
                    break
            hull.append((k, r[b, k]))
        hk, hr = zip(*hull)
        env[b] = np.maximum(env[b], np.interp(np.arange(nz), hk, hr))
    for _ in range(3):
        env = (np.roll(env, 1, 0) + 2 * env + np.roll(env, -1, 0)) / 4
        env[:, 1:-1] = (env[:, :-2] + 2 * env[:, 1:-1] + env[:, 2:]) / 4
    moved = 0
    for v, b, k, rr in pts:
        # A stray vertex left far out by the solver lifts its whole hull column; capped, the bridge spans the
        # pec step (about 2 cm) without flinging fabric across the torso on an unlucky drape.
        want = min(env[b, k], rr + max_push)
        if want > rr + 1e-5:
            f = want / rr
            v.co.x, v.co.y = cx + (v.co.x - cx) * f, cy + (v.co.y - cy) * f
            moved += 1
    return moved


def membrane(bm, iterations, gap, bvh=None, pin=lambda v: False, sleeved=False):
    """Alternate relaxation with push-out so the shell spans concavities (sternum, abdominal grooves, gluteal fold)
    the way stretched fabric does, instead of painting the body's relief onto the garment."""
    for _ in range(iterations):
        relax(bm, 1, .5, boundary_factor=.5, pin=pin)
        clear_skin(bm, gap, bvh, sleeved)


def straight_drop(bm, axis_xy, z_from, z_to, taper, select):
    """Below its widest girth a cut-and-sewn garment falls straight: no vertex below `z_from` (toward `z_to`) may sit
    inside the girth measured at `z_from`, per azimuth, less a linear taper."""
    bins = 96
    ref = np.zeros(bins)
    cx, cy = axis_xy
    span = abs(z_to - z_from)
    band = [v for v in bm.verts if select(v) and abs(v.co.z - z_from) < .025]
    for v in band:
        a = math.atan2(v.co.x - cx, -(v.co.y - cy))
        b = int((a + math.pi) / (2 * math.pi) * bins) % bins
        ref[b] = max(ref[b], math.hypot(v.co.x - cx, v.co.y - cy))
    # Fill empty bins and smooth so the reference girth has no notches.
    for _ in range(3):
        ref = np.where(ref > 0, ref, np.maximum(np.roll(ref, 1), np.roll(ref, -1)))
    ref = (np.roll(ref, 1) + 2 * ref + np.roll(ref, -1)) / 4
    for v in bm.verts:
        if not select(v):
            continue
        depth = (z_from - v.co.z) / (z_from - z_to) if z_from != z_to else 0
        if depth <= 0:
            continue
        a = math.atan2(v.co.x - cx, -(v.co.y - cy))
        b = int((a + math.pi) / (2 * math.pi) * bins) % bins
        want = ref[b] * (1 - taper * min(1.0, depth))
        r = math.hypot(v.co.x - cx, v.co.y - cy)
        if r < want and r > 1e-6:
            k = want / r
            v.co.x = cx + (v.co.x - cx) * k
            v.co.y = cy + (v.co.y - cy) * k


def boundary_loops(bm):
    """Ordered boundary loops of a bmesh, each a list of verts."""
    edges = {e for e in bm.edges if e.is_boundary}
    loops = []
    while edges:
        e = edges.pop()
        loop = [e.verts[0], e.verts[1]]
        while True:
            nxt = [x for x in loop[-1].link_edges if x in edges]
            if not nxt:
                break
            edges.discard(nxt[0])
            o = nxt[0].other_vert(loop[-1])
            if o is loop[0]:
                break
            loop.append(o)
        loops.append(loop)
    return loops


def rebuild_hem(bm, hem_z, band, rows, axis_xy, shell=None, margin=0.0, region=lambda co: True):
    """Replace the bottom `band` of a tube with `rows` clean rings ending exactly at `hem_z`.

    A plane cut through a dense body mesh leaves sliver triangles along the hem; draped cloth folds those into
    spikes. Regenerated rings follow the tube's own radius per azimuth (smoothed), so the hem is a level, even edge
    that the solver can fold like fabric.
    """
    cx, cy = axis_xy
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if any(v.co.z < hem_z + band for v in f.verts)
                               and all(region(v.co) for v in f.verts)], context='FACES')
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    keep_largest(bm)
    loops = boundary_loops(bm)
    inside = [l for l in loops if all(region(v.co) for v in l)]
    assert inside, f'no hem loop in region: {[(len(l), round(min(v.co.z for v in l), 3), round(max(v.co.z for v in l), 3), round(min(v.co.x for v in l), 3), round(max(v.co.x for v in l), 3)) for l in loops]}'
    loop = min(inside, key=lambda l: sum(v.co.z for v in l) / len(l))
    deform = bm.verts.layers.deform.active
    n = len(loop)
    ang = np.array([math.atan2(v.co.x - cx, -(v.co.y - cy)) for v in loop])
    rad = np.array([math.hypot(v.co.x - cx, v.co.y - cy) for v in loop])
    top = np.array([v.co.z for v in loop])
    for _ in range(6):
        rad = (np.roll(rad, 1) + 2 * rad + np.roll(rad, -1)) / 4
    prev = loop
    for k in range(1, rows + 1):
        t = k / rows
        ring = []
        for i, v in enumerate(loop):
            z = top[i] + (hem_z - top[i]) * t
            r = rad[i]
            co = Vector((cx + r * math.sin(ang[i]), cy - r * math.cos(ang[i]), z))
            if shell is not None:
                shell.push_out(co, margin)
            nv = bm.verts.new(co)
            for g, w in v[deform].items():
                nv[deform][g] = w
            ring.append(nv)
        # Ring radii after the layer push are smoothed again so the hem does not inherit the shell's bin steps.
        rr = np.array([math.hypot(x.co.x - cx, x.co.y - cy) for x in ring])
        for _ in range(4):
            rr = (np.roll(rr, 1) + 2 * rr + np.roll(rr, -1)) / 4
        for x, r, a in zip(ring, rr, ang):
            x.co.x, x.co.y = cx + r * math.sin(a), cy - r * math.cos(a)
        for i in range(n):
            a, b = prev[i], prev[(i + 1) % n]
            c, d = ring[(i + 1) % n], ring[i]
            try:
                bm.faces.new((a, b, c, d))
            except ValueError:
                pass
        prev = ring
    bm.normal_update()
    # Faces are wound from the old loop's order; flip the whole mesh outward if the hem came out inside-out.
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.normal_update()
    # recalc_face_normals picks a consistent winding, not necessarily the outward one; a garment must face away
    # from the body or every later offset along the normal pushes it inward.
    outward = sum((f.normal.x * (f.calc_center_median().x - cx) + f.normal.y * (f.calc_center_median().y - cy))
                  for f in bm.faces)
    if outward < 0:
        bmesh.ops.reverse_faces(bm, faces=list(bm.faces))
        bm.normal_update()
    return n


def level_hem(bm, axis_xy, band, harmonics, region=lambda co: True):
    """Refit a draped hem to a low-order curve: a sewn, taped hem is a stiff band, so it hangs in a few broad
    waves; the solver's per-vertex buckles along the free edge read as a crumpled sausage. The correction fades
    out over `band` so the folds above the hem stay as draped."""
    cx, cy = axis_xy
    loops = [l for l in boundary_loops(bm) if all(region(v.co) for v in l)]
    loop = min(loops, key=lambda l: sum(v.co.z for v in l) / len(l))
    ang = np.array([math.atan2(v.co.x - cx, -(v.co.y - cy)) for v in loop])
    rad = np.array([math.hypot(v.co.x - cx, v.co.y - cy) for v in loop])
    z = np.array([v.co.z for v in loop])
    basis = np.stack([np.ones_like(ang)] + [f(k * ang) for k in range(1, harmonics + 1) for f in (np.cos, np.sin)], 1)
    fr = basis @ np.linalg.lstsq(basis, rad, rcond=None)[0]
    fz = basis @ np.linalg.lstsq(basis, z, rcond=None)[0]
    # Each vertex above the hem takes the correction of the nearest hem vertex by azimuth, weighted by height.
    hem_top = float(fz.max())
    order = np.argsort(ang)
    sa = ang[order]
    for v in bm.verts:
        if not region(v.co):
            continue
        a = math.atan2(v.co.x - cx, -(v.co.y - cy))
        i = order[min(len(sa) - 1, int(np.searchsorted(sa, a)))]
        w = 1.0 - smooth01(0.0, band, v.co.z - z[i])
        if w <= 0:
            continue
        r = math.hypot(v.co.x - cx, v.co.y - cy)
        if r < 1e-6:
            continue
        k = (r + (fr[i] - rad[i]) * w) / r
        v.co.x, v.co.y = cx + (v.co.x - cx) * k, cy + (v.co.y - cy) * k
        v.co.z += (fz[i] - z[i]) * w
    bm.normal_update()
    return float(np.abs(rad - fr).max() + np.abs(z - fz).max())


class RadialShell:
    """Outer radius of a garment per height and azimuth about a vertical axis.

    Layer clearance by nearest surface point misfires at an open garment's rim, where the nearest normal can point
    anywhere; around the pelvis both layers are near-cylindrical, so pushing outward radially is unambiguous.
    """

    def __init__(self, points, axis_xy, z_lo, z_hi, dz=.01, bins=72):
        self.cx, self.cy = axis_xy
        self.z_lo, self.z_hi, self.dz, self.bins = z_lo, z_hi, dz, bins
        rows = int(math.ceil((z_hi - z_lo) / dz)) + 1
        self.r = np.zeros((rows, bins))
        for p in points:
            if z_lo <= p.z <= z_hi:
                i, j = self._cell(p)
                self.r[i, j] = max(self.r[i, j], math.hypot(p.x - self.cx, p.y - self.cy))
        for _ in range(4):
            self.r = np.where(self.r > 0, self.r, np.maximum(np.roll(self.r, 1, 1), np.roll(self.r, -1, 1)))
        self.r = np.maximum(self.r, np.maximum(np.roll(self.r, 1, 0), np.roll(self.r, -1, 0)) * (self.r > 0))

    def _cell(self, p):
        i = int((p.z - self.z_lo) / self.dz)
        a = math.atan2(p.x - self.cx, -(p.y - self.cy))
        return min(i, self.r.shape[0] - 1), int((a + math.pi) / (2 * math.pi) * self.bins) % self.bins

    def push_out(self, co, margin):
        if not (self.z_lo <= co.z <= self.z_hi):
            return 0.0
        i, j = self._cell(co)
        want = self.r[i, j] + margin
        r = math.hypot(co.x - self.cx, co.y - self.cy)
        if self.r[i, j] <= 0 or r >= want or r < 1e-6:
            return 0.0
        k = want / r
        co.x = self.cx + (co.x - self.cx) * k
        co.y = self.cy + (co.y - self.cy) * k
        return want - r


MATS = {}
for name in C.ATLAS_MATERIALS:
    m = bpy.data.materials.new('FE ' + name); m.use_nodes = True
    MATS[name] = m
skin.data.materials.clear(); skin.data.materials.append(MATS['skin'])
eyes = bpy.data.objects['FE Eyes']; eyes.data.materials.clear(); eyes.data.materials.append(MATS['eyes'])

def bone_point(name, t):
    b = B[name]
    return b.head_local.lerp(b.tail_local, t), (b.tail_local - b.head_local).normalized()

hip_z = B['thigh.L'].head_local.z
ankle_z = B['foot.L'].head_local.z
neck_z = B['neck'].head_local.z
# A jersey hem below the crotch follows the inner thighs and reads as a leotard; the hem and the hidden shorts
# waist are placed relative to the measured crotch so every body type gets an untucked tube.
gen_mask = skin.data.attributes['fe_genitals'].data
# The crotch is where the midline first runs out of skin below the hips: with the feet under the hips the inner
# thighs touch the midline again lower down, so the lowest midline skin is not the crotch.
mid = sorted(v.co.z for v in skin.data.vertices if abs(v.co.x) < .02 and .4 < v.co.z < hip_z)
crotch_z = hip_z
for z in reversed(mid):
    if crotch_z - z > .015:
        break
    crotch_z = z
K['jerseyHemZ'] = max(K['jerseyHemZ'], crotch_z + K['hemAboveCrotch'])
K['shortsWaistZ'] = max(K['shortsWaistZ'], K['jerseyHemZ'] + K['shortsUnderJersey'])
report['crotchZ'], report['jerseyHemZ'] = crotch_z, K['jerseyHemZ']

gid = {g.name: g.index for g in skin.vertex_groups}
deform = None
def wsum(v, names):
    d = v[deform]
    return sum(d.get(gid[n], 0) for n in names if n in gid)

# ---------------- Shorts ----------------
# Built first: the untucked jersey must hang outside the shorts, so the jersey clears against them.
shorts = duplicate('FE Shorts')
bm = bmesh.new(); bm.from_mesh(shorts.data); deform = bm.verts.layers.deform.active
arm_all = [f'{p}.{s}' for p in ARM for s in C.SIDES]
bmesh.ops.delete(bm, geom=[v for v in bm.verts if wsum(v, arm_all) > .3], context='VERTS')
cut(bm, Vector((0, 0, K['shortsWaistZ'])), Vector((0, 0, 1)))
for s in C.SIDES:
    co, axis = bone_point(f'thigh.{s}', K['shortsT'])
    leg = [f'{p}.{s}' for p in LEG] + [f'hip_support.{s}']
    cut(bm, co, axis, lambda v, d, names=leg: wsum(v, names) > .3)
keep_largest(bm)
relax(bm, K['shortsRelax'], .5, boundary_factor=.5)
for v in bm.verts:
    # Shorts flare toward the hem the way a loose woven leg opening does, without tracing the gluteal fold.
    hem = max(0., min(1., (K['shortsWaistZ'] - v.co.z) / (K['shortsWaistZ'] - B['thigh.L'].head_local.lerp(B['thigh.L'].tail_local, K['shortsT']).z)))
    v.co += v.normal * (K['shortsEase'] + K['shortsFlare'] * hem ** 1.5)
report['shortsMaxPushMm'] = clear_skin(bm, K['shortsGap']) * 1000
relax(bm, 2, .3, boundary_factor=.6)
clear_skin(bm, K['shortsGap'])
# The lowered arms put the curled hands beside the jersey hem; colliding with them flicked hem vertices metres away.
# Fabric never drapes onto a hand at rest, so the drape collides with a body proxy without hands and forearms.
body_proxy = bpy.data.objects.new('FE Collision Body', skin.data.copy())
bpy.context.scene.collection.objects.link(body_proxy)
_pb = bmesh.new(); _pb.from_mesh(body_proxy.data); _pd = _pb.verts.layers.deform.active
_arm_ids = {gid[n] for n in gid if n.startswith(('hand.', 'forearm', 'lowerarm', 'thumb', 'index', 'middle', 'ring', 'little'))}
bmesh.ops.delete(_pb, geom=[v for v in _pb.verts if sum(w for g, w in v[_pd].items() if g in _arm_ids) > .3], context='VERTS')
_pb.to_mesh(body_proxy.data); _pb.free()
collider(body_proxy, .004)
if CLOTH:
    Sh = CLOTH['shorts']
    deform = bm.verts.layers.deform.active
    membrane(bm, Sh['membrane'], K['shortsGap'])
    # Football shorts fall straight from the widest point of the seat to the crotch, then each leg opens slightly
    # (A-line) to its hem: a trapezoid from the side, never a second skin over the glutes.
    seat_z = B['thigh.L'].head_local.z - Sh['seatBelowHip']
    straight_drop(bm, (0.0, B['pelvis'].head_local.y + Sh['seatAxisDy']), seat_z, crotch_z, 0.0,
                  lambda v: v.co.z > crotch_z + .015)
    for s_, sx in (('L', 1), ('R', -1)):
        hip = B[f'thigh.{s_}'].head_local
        leg = lambda v, sx=sx: v.co.x * sx > .01 and v.co.z <= crotch_z + .015
        straight_drop(bm, (hip.x + sx * Sh['legAxisDx'], hip.y), crotch_z + .015, crotch_z - .2, -Sh['legFlare'], leg)
    membrane(bm, Sh['membrane'] // 2, K['shortsGap'])
    # The flare widens each leg about its own axis, which swings the inseam across the midline into the other leg;
    # real legs meet flat at the inseam, so the inner face stops just short of the midline.
    # Leg membership comes from the skinning, not the sign of x, because the crossed vertices are on the wrong side.
    legs_of = {s_: [f'{p}.{s_}' for p in LEG] + [f'hip_support.{s_}'] for s_ in C.SIDES}
    for v in bm.verts:
        if v.co.z < crotch_z:
            sx = 1 if wsum(v, legs_of['L']) >= wsum(v, legs_of['R']) else -1
            v.co.x = sx * max(v.co.x * sx, Sh['inseamGap'])
    # Each leg opening becomes a level hem of clean rings: the relaxed cut curled inward like an elastic cuff.
    for s_, sx in (('L', 1), ('R', -1)):
        legs = [v.co for v in bm.verts if v.co.x * sx > .02 and v.co.z < crotch_z]
        hem_z = min(c.z for c in legs) + Sh['hemRaise']
        ring = [c for c in legs if c.z < hem_z + Sh['hemBand'] + .02]
        centre = (sum(c.x for c in ring) / len(ring), sum(c.y for c in ring) / len(ring))
        report[f'shortsHemLoop{s_}'] = rebuild_hem(bm, hem_z, Sh['hemBand'], Sh['hemRows'], centre,
                                                   region=lambda co, sx=sx: co.x * sx > 0 and co.z < crotch_z)
    waist_top = max(v.co.z for v in bm.verts)
    # The elastic waistband holds; everything below it hangs and folds.
    shorts_pin = lambda co: smooth01(waist_top - CLOTH['shorts']['pinDepth'], waist_top - .005, co.z)
    hi_shorts, report['shortsDrapeMoveM'] = drape('FE Shorts', bm, shorts_pin, CLOTH['shorts'])
    draped = [v.co.copy() for v in bm.verts]
    clear_skin(bm, K['shortsGap'])
    for s_, sx in (('L', 1), ('R', -1)):
        leg = lambda v, sx=sx: v.co.x * sx > 0 and v.co.z < crotch_z
        top = [v.co for v in bm.verts if leg(v) and v.co.z > crotch_z - .05]
        axis = (sum(c.x for c in top) / len(top), sum(c.y for c in top) / len(top))
        hem_z = min(v.co.z for v in bm.verts if leg(v))
        hang_free(bm, axis, widest(top, axis) + Sh['legOpen'], crotch_z - .01, hem_z + .02, Sh['flute'], leg)
        for v in bm.verts:
            if leg(v):
                v.co.x = sx * max(v.co.x * sx, Sh['inseamGap'])
                # The rings end level: the drape left the free edge puckered.
                if v.is_boundary:
                    v.co.z = hem_z
        relax(bm, 4, .4, boundary_factor=.4, pin=lambda v: not leg(v) or v.co.z > crotch_z - .03)
    clear_skin(bm, K['shortsGap'])
    carry_to_hi(hi_shorts, draped, bm)
finish(shorts, bm, 'shorts', K['clothThickness'], rim_material='trim')
shorts_bvh = BVHTree.FromPolygons([v.co.copy() for v in shorts.data.vertices], [tuple(p.vertices) for p in shorts.data.polygons])

# ---------------- Jersey ----------------
jersey = duplicate('FE Jersey')
bm = bmesh.new(); bm.from_mesh(jersey.data)
deform = bm.verts.layers.deform.active
for s in C.SIDES:
    co, axis = bone_point(f'upper_arm.{s}', K['sleeveT'])
    arm_names = [f'{p}.{s}' for p in ARM] + [f'axilla_support.{s}']
    cut(bm, co, axis, lambda v, d, names=arm_names: wsum(v, names) > .15)
# The shirt falls past the groin, where the body's surface folds in on itself: the shell stops above it and the hem's
# clean rings carry the cloth the rest of the way down.
shell_z = K['jerseyHemZ'] + (CLOTH['jersey']['hemBand'] if CLOTH else 0)
cut(bm, Vector((0, 0, shell_z)), Vector((0, 0, -1)))
report['jerseyEdgeAfterCuts'] = longest(bm)
# Crew neckline: an elliptical opening on a plane that dips at the front, so it never clips the shoulders.
z_front, z_back = neck_z + K['collarFrontDz'], neck_z + K['collarBackDz']
# The opening is sized from the measured neck just above the neckline: a fixed ellipse failed to encircle a
# more muscular neck, which left the head attached to the jersey.
# Probed above the trapezius slope so the shoulders do not widen the opening into a boat neck.
band = [v.co for v in skin.data.vertices if z_back + K['collarProbeLow'] < v.co.z < z_back + K['collarProbeHigh']
        and abs(v.co.x) < .10 and abs(v.co.y - B['neck'].head_local.y) < .12]
neck_y = (max(p.y for p in band) + min(p.y for p in band)) / 2 + K['collarDy']
ca = max(K['collarA'], max(abs(p.x) for p in band) + K['collarMargin'])
cb = max(K['collarB'], (max(p.y for p in band) - min(p.y for p in band)) / 2 + K['collarMargin'])
report['collarEllipse'] = {'a': ca, 'b': cb, 'centreY': neck_y}
def collar_z(y):
    return z_front + (z_back - z_front) * max(0., min(1., (y - (neck_y - cb)) / (2 * cb)))
def in_neck(co):
    return (co.x / ca) ** 2 + ((co.y - neck_y) / cb) ** 2 < 1 and co.z > collar_z(co.y)
bmesh.ops.delete(bm, geom=[f for f in bm.faces if any(in_neck(v.co) for v in f.verts)], context='FACES')
bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
keep_largest(bm, seeds=[B['chest'].head_local + Vector((0, -.12, 0))])
report['jerseyEdgeAfterNeck'] = longest(bm)
for v in bm.verts:
    if v.is_boundary and v.co.z > K['jerseyHemZ'] + .3 and abs(v.co.x) < ca * 1.6:
        r = math.sqrt((v.co.x / ca) ** 2 + ((v.co.y - neck_y) / cb) ** 2)
        v.co.x /= r; v.co.y = neck_y + (v.co.y - neck_y) / r; v.co.z = collar_z(v.co.y)
relax(bm, K['jerseyRelax'], .5, boundary_factor=.5)
report['jerseyEdgeAfterRelax'] = longest(bm)
for v in bm.verts:
    # Fabric hangs straight from the chest and shoulder blades instead of tracing the waist.
    waist = math.exp(-((v.co.z - K['waistZ']) / .16) ** 2)
    v.co += v.normal * (K['jerseyEase'] + K['jerseyWaistEase'] * waist)
report['jerseyMaxPushMm'] = clear_skin(bm, K['jerseyGap'], sleeved=True) * 1000
relax(bm, 2, .3, boundary_factor=.6)
report['jerseyMaxPush2Mm'] = clear_skin(bm, K['jerseyGap'], sleeved=True) * 1000
report['jerseyOverShortsPushMm'] = clear_skin(bm, K['jerseyOverShortsGap'], shorts_bvh) * 1000
if CLOTH:
    J = CLOTH['jersey']
    deform = bm.verts.layers.deform.active
    arm_names = [f'{p}.{s}' for p in ARM for s in C.SIDES] + [f'axilla_support.{s}' for s in C.SIDES]
    torso = lambda v: wsum(v, arm_names) < .3
    # The middle of the hips. The spine runs along the back, and radii taken from it changed so fast with direction there
    # that smoothing them left a corner on each flank.
    deep = [v.co.y for v in body_proxy.data.vertices if K['jerseyHemZ'] < v.co.z < K['waistZ']]
    trunk = (0.0, (min(deep) + max(deep)) / 2)
    # Once the collar is sewn on, the seam under it is no longer an edge, but it is held just as still.
    neck_ring = lambda v: ((v.is_boundary or any(f.material_index == 1 for f in v.link_faces))
                           and v.co.z > K['jerseyHemZ'] + .3 and abs(v.co.x) < ca * 1.6)
    membrane(bm, J['membrane'], K['jerseyGap'], pin=neck_ring, sleeved=True)
    # The widest girth of the chest and lats sets the straight fall to the hem.
    girth_z = B['chest'].head_local.z + J['girthAboveChest']
    hang_straight(bm, trunk, girth_z, shell_z, J['hangSpan'], torso)
    membrane(bm, J['membrane'] // 2, K['jerseyGap'], pin=neck_ring, sleeved=True)
    shorts_shell = RadialShell([v.co for v in shorts.data.vertices], trunk,
                               crotch_z, max(v.co.z for v in shorts.data.vertices) + .01)
    report['jerseyHemLoop'] = rebuild_hem(bm, K['jerseyHemZ'], J['hemBand'] + .012, J['hemRows'],
                                          trunk, shorts_shell, J['overShorts'])

def collar_band(bm):
    """Snap the neckline to a low-order smooth curve, then add a ribbed collar band like a real kit's."""
    deform = bm.verts.layers.deform.active
    ring = [v for v in bm.verts if v.is_boundary and v.co.z > K['jerseyHemZ'] + .3 and abs(v.co.x) < .16]
    cx = 0.0; cy = sum(v.co.y for v in ring) / len(ring)
    th = np.array([math.atan2(v.co.x - cx, -(v.co.y - cy)) for v in ring])
    r = np.array([math.hypot(v.co.x - cx, v.co.y - cy) for v in ring]); z = np.array([v.co.z for v in ring])
    basis = lambda t: np.stack([np.ones_like(t)] + [f(k * t) for k in range(1, 5) for f in (np.cos, np.sin)], axis=1)
    cr = np.linalg.lstsq(basis(th), r, rcond=None)[0]; cz = np.linalg.lstsq(basis(th), z, rcond=None)[0]
    for v, t in zip(ring, th):
        rr, zz = basis(np.array([t])) @ cr, basis(np.array([t])) @ cz
        v.co = Vector((cx + rr[0] * math.sin(t), cy - rr[0] * math.cos(t), zz[0]))
    # The cut leaves the neckline's vertices bunched and spread, and a curve drawn through those kinks between them.
    order = np.argsort(th)
    even = -math.pi + 2 * math.pi * (np.arange(len(ring)) + .5) / len(ring)
    # Halfway: moved all the way to even steps, some would fold the triangles under them.
    for i, t in zip(order, (even + th[order]) / 2):
        rr, zz = basis(np.array([t])) @ cr, basis(np.array([t])) @ cz
        ring[i].co = Vector((cx + rr[0] * math.sin(t), cy - rr[0] * math.cos(t), zz[0]))
    # Sewn to the neckline's own vertices: a band merely laid over the edge cut through the shirt on every other body.
    ring = [v for _, v in sorted(zip(th, ring), key=lambda pair: pair[0])]
    n, height = len(ring), K['collarBandHeight']
    tree = skin_bvh()
    # A hair further out than every later pass clears the shirt to, so none of them moves the seam.
    off = K['jerseyGap'] + .0005

    def resting(points):
        """The points laid on the skin, evened out along the ring: what the neck's own relief does is not the collar's."""
        for _ in range(4):
            points = [(points[i - 1] + points[i] * 2 + points[(i + 1) % n]) / 4 for i in range(n)]
        laid = []
        for q in points:
            hit, normal, _, _ = tree.find_nearest(q)
            laid.append(q + normal * max(0., off - (q - hit).dot(normal)))
        return laid

    for v, q in zip(ring, resting([v.co.copy() for v in ring])):
        v.co = q
    # A crew collar is a strip of rib that carries on from the shirt and follows the neck, no thicker than the shirt.
    loops, last = [ring], [v.co.copy() for v in ring]
    for _ in range(2):
        climbed = []
        for q in last:
            normal = tree.find_nearest(q)[1]
            up = Vector((cx - q.x, cy - q.y, 0)).normalized() * K['collarBandLean'] + Vector((0, 0, 1))
            climbed.append(q + (up - normal * up.dot(normal)).normalized() * height / 2)
        last = resting(climbed)
        loop = []
        for v, q in zip(ring, last):
            nv = bm.verts.new(q)
            for k, w in v[deform].items():
                nv[deform][k] = w
            loop.append(nv)
        loops.append(loop)
    for a, b in zip(loops, loops[1:]):
        for i in range(n):
            f = bm.faces.new((a[i], a[(i + 1) % n], b[(i + 1) % n], b[i]))
            f.material_index = 1
    bm.normal_update()
    return n

report['jerseyEdgeBeforeBand'] = longest(bm)
report['collarRingVertices'] = collar_band(bm)
report['jerseyEdgeAfterBand'] = longest(bm)
if CLOTH:
    # The hem starts overlapping the shorts' waistband; it must start outside that layer or the solver tangles it.
    # The jersey collides with the body only: it starts radially outside the shorts (rebuild_hem) and, at its real
    # weight, does not sag inward; extra colliders around the waistband made the light cloth explode.
    # The yoke rests on the trapezius and shoulder caps; the body of the shirt and the sleeves hang from it.
    ring_pts = [v.co.copy() for v in bm.verts if v.co.z > K['jerseyHemZ'] + .3 and abs(v.co.x) < ca * 1.7
                and (v.is_boundary or any(f.material_index == 1 for f in v.link_faces))]
    ring_kd = KDTree(len(ring_pts))
    for i, p_ in enumerate(ring_pts):
        ring_kd.insert(p_, i)
    ring_kd.balance()
    J = CLOTH['jersey']
    jersey_pin = lambda co: max(smooth01(J['pinRing'], .01, ring_kd.find(co)[2]),
                                smooth01(neck_z - J['pinDepth'], neck_z - .03, co.z), sleeve_at(co))
    # The sleeves are laid by sleeve_tube afterwards. Held still here, they cannot be crushed between arm and ribs,
    # where the solver tore the longer ones apart.
    sleeve_kd = KDTree(len(bm.verts))
    for i, v in enumerate(bm.verts):
        sleeve_kd.insert(v.co, i)
    sleeve_kd.balance()
    sleeve_share = [smooth01(.3, .6, wsum(v, arm_names)) for v in bm.verts]
    sleeve_at = lambda co: sleeve_share[sleeve_kd.find(co)[1]]
    over = lambda co: shorts_shell.push_out(co, J['overShorts'])
    _pb = bmesh.new(); _pb.from_mesh(body_proxy.data); _pd = _pb.verts.layers.deform.active
    bmesh.ops.delete(_pb, geom=[v for v in _pb.verts if sum(w for g, w in v[_pd].items() if g in limb_bvh()[0]) > .6], context='VERTS')
    _pb.to_mesh(body_proxy.data); _pb.free()
    hi_jersey, report['jerseyDrapeMoveM'] = drape('FE Jersey', bm, jersey_pin, J, prepare=over)
    draped = [v.co.copy() for v in bm.verts]
    report['jerseySunkRepaired'] = repair_sunk(bm, J['sunkLimit'], K['jerseyGap'])
    report['jerseyEdgeAfterDrape'] = longest(bm)
    clear_skin(bm, K['jerseyGap'], sleeved=True)
    report['jerseyEdgeAfterClear'] = longest(bm)
    soften_shoulders(bm, CLOTH['weights'])
    # The base mesh only carries the silhouette; folds reach the game through the normal map baked from the drape.
    # Bridging the torso again after the drape stops the abdominal grooves reading through the shirt. The sleeves
    # keep their drape: bridged closer to the arm, the skin poked through them when the arm swung back.
    membrane(bm, J['postMembrane'], K['jerseyGap'], pin=lambda v: neck_ring(v) or not torso(v), sleeved=True)
    # Relaxation creeps back into the pec crease and the waist; the straight fall from the chest is restored.
    hang_straight(bm, trunk, girth_z, K['jerseyHemZ'], J['hangSpan'], torso)
    # Below the chest a front panel spans the abdominal grooves and the nipples rather than following them.
    report['jerseyFrontBridged'] = bridge_front(bm, trunk, K['jerseyHemZ'] + .03,
                                                B['chest'].head_local.z + J['bridgeAboveChest'], J['bridgeWindow'],
                                                lambda v: torso(v) and not neck_ring(v), J['bridgeMaxPush'])
    relax(bm, 2, .3, boundary_factor=.5, pin=lambda v: not torso(v) or neck_ring(v))
    clear_skin(bm, K['jerseyGap'], sleeved=True)
    # Where the jersey falls over the shorts' waistband the solver leaves tight buckles; the lower body of a real
    # shirt hangs in a few soft folds there, so that band is relaxed and re-cleared before the hem is refit.
    lower = K['jerseyHemZ'] + J['lowerRelaxBand']
    # Alternating, like membrane(): one relaxation then a push off both the body and the shorts, so the band spans
    # the waistband's gathers instead of printing them.
    for _ in range(J['lowerRelax']):
        relax(bm, 1, .5, boundary_factor=.5, pin=lambda v: v.co.z > lower or not torso(v))
        clear_skin(bm, K['jerseyGap'], sleeved=True)
        for v in bm.verts:
            if v.co.z < lower:
                over(v.co)
    # Below the waist nothing holds the shirt: it falls straight past the hips and the shorts. Following them instead
    # stepped it out over the waistband like the skirt of a breastplate.
    hips = [v.co for o in (body_proxy, shorts) for v in o.data.vertices if K['jerseyHemZ'] - .01 < v.co.z < J['skirtFrom']]
    hang_free(bm, trunk, widest(hips, trunk) + J['overShorts'], J['skirtFrom'], K['shortsWaistZ'], J['flute'], torso)
    hang_straight(bm, trunk, girth_z, K['shortsWaistZ'], J['hangSpan'], lambda v: torso(v) and v.co.z > K['shortsWaistZ'])
    report['jerseyHemLevelM'] = level_hem(bm, trunk, J['hemLevelBand'], J['hemHarmonics'],
                                          region=lambda co: co.z < K['jerseyHemZ'] + .15)
    report['jerseyOverShortsRadialMm'] = max(over(v.co) for v in bm.verts) * 1000
    # A shirt rests on the acromion and hangs from it; the drape left the shoulders and sleeve caps floating
    # 1.5-2 cm off the deltoid, which read as shoulder pads. The standoff there is capped, then re-relaxed.
    girth_z = B['chest'].head_local.z + J['girthAboveChest']
    upper = lambda v: torso(v) and v.co.z > girth_z and abs(v.co.x) > J['shoulderFromX']
    sb = skin_bvh()
    capped = 0
    for v in bm.verts:
        if upper(v) and not neck_ring(v):
            hit, nrm, _, _ = sb.find_nearest(v.co)
            # The underarm is left alone: drawn in, the skin poked through it on the arm swing.
            if hit is not None and nrm.z > J['capMinNormalZ'] and (v.co - hit).dot(nrm) > J['capGap']:
                v.co -= nrm * ((v.co - hit).dot(nrm) - J['capGap'])
                capped += 1
    relax(bm, 3, .3, boundary_factor=.5, pin=lambda v: not upper(v) or neck_ring(v))
    clear_skin(bm, K['jerseyGap'], sleeved=True)
    report['jerseyShoulderCapped'] = capped
    for s_ in C.SIDES:
        report[f'sleeveTube{s_}'] = sleeve_tube(bm, s_, J)
    relax(bm, 2, .3, boundary_factor=.3, pin=lambda v: torso(v) or neck_ring(v))
    clear_skin(bm, K['jerseyGap'], sleeved=True)
    # Fabric spans the nipples; the covered skin is hidden at runtime, so the cloth there is laid on a smooth surface
    # instead of being pushed back over them (the bridge's hull keeps peaks). A local relax left single vertices
    # dented a few millimetres on the irregular low-res mesh, which read as a nipple point; the front is refit to a
    # quadratic patch through the surrounding ring of fabric instead.
    nip = skin.data.attributes.get('fe_nipple')
    if nip is not None:
        pts = [v.co for v in skin.data.vertices if nip.data[v.index].value > .5]
        for sx in (1, -1):
            side_pts = [p_ for p_ in pts if p_.x * sx > 0]
            if not side_pts:
                continue
            c = sum(side_pts, Vector()) / len(side_pts)
            R = J['nippleFlatten']
            front = [v for v in bm.verts if v.co.y < c.y + .02 and (v.co - c).length < 2 * R]
            ring = [v.co for v in front if (v.co - c).length >= R]
            A = np.array([[1, q.x - c.x, q.z - c.z, (q.x - c.x) ** 2, (q.x - c.x) * (q.z - c.z), (q.z - c.z) ** 2]
                          for q in ring])
            coef = np.linalg.lstsq(A, np.array([q.y for q in ring]), rcond=None)[0]
            moved = 0
            for v in front:
                d = (v.co - c).length
                if d < R:
                    dx, dz = v.co.x - c.x, v.co.z - c.z
                    fit = coef @ np.array([1, dx, dz, dx * dx, dx * dz, dz * dz])
                    t = min(1.0, max(0.0, (R - d) / (.3 * R)))
                    v.co.y += (fit - v.co.y) * t * t * (3 - 2 * t)
                    moved += 1
            report.setdefault('nippleFlattened', []).append(moved)
    smooth_armpits(bm, J['armpitReach'], J['armpitRelax'])
    carry_to_hi(hi_jersey, draped, bm)
    follow_below(bm, shorts, K['shortsWaistZ'], K['shortsWaistZ'] - CLOTH['weights']['followSpan'],
                 CLOTH['weights']['followSmooth'])
    report['jerseyEdgeAfterOver'] = longest(bm)
finish(jersey, bm, 'jersey', K['clothThickness'], rim_material='trim')

# ---------------- Socks ----------------
socks = duplicate('FE Socks')
bm = bmesh.new(); bm.from_mesh(socks.data); deform = bm.verts.layers.deform.active
# The thigh is included so the cut plane alone defines the sock top; the kneecap skin is thigh-weighted and
# dropping it cut a V notch into the cuff.
leg_all = [f'{p}.{s}' for p in ('thigh', 'shin', 'foot', 'toe', 'knee_support') for s in C.SIDES]
bmesh.ops.delete(bm, geom=[v for v in bm.verts if wsum(v, leg_all) < .5], context='VERTS')
for s in C.SIDES:
    co, axis = bone_point(f'shin.{s}', K['sockTopT'])
    cut(bm, co, -axis, lambda v, d, sx=1 if s == 'L' else -1: v.co.x * sx > 0)
cut(bm, Vector((0, 0, K['sockBottomZ'])), Vector((0, 0, -1)))
keep_largest(bm, count=2)
relax(bm, 3, .4, boundary_factor=.5)
for v in bm.verts:
    v.co += v.normal * K['sockEase']
clear_skin(bm, K['sockGap'])
finish(socks, bm, 'socks', .0015, rim_material='trim')

# ---------------- Boots ----------------
boots = duplicate('FE Boots')
# A boot is a lasted shell, not a copy of the foot: the skin's toes, arch and ankle relief all showed through every
# offset or hull of the foot surface and read as a swollen bare foot. boot_geo.py lofts an upper from slices of the
# foot and adds the parts that make it read as equipment: padded collar, tongue, laces, outsole plate and studs.
bspec = importlib.util.spec_from_file_location('pa_boot_geo', Path(__file__).with_name('boot_geo.py'))
BG = importlib.util.module_from_spec(bspec); bspec.loader.exec_module(BG)
collar_z = ankle_z + K['bootCollarDz']
_sb = skin_bvh()
boot_report = {}


def clear_upper(bm):
    boot_report['minClearanceBeforeMm'] = min(
        (v.co - hit[0]).dot(hit[1]) for v in bm.verts for hit in [_sb.find_nearest(v.co)] if hit[0] is not None) * 1000
    # A synthetic upper is stretched taut over the foot's high points; pushing it once off the skin printed every
    # bump (the Achilles tendon became a ridge down the heel). Alternating smoothing and pushing tents it instead.
    # Above the sock's lower edge it also clears the sock (ease plus thickness), or the sock pokes through the collar.
    free = [v for v in bm.verts if v.co.z > K['boot']['upperBottom'] + .004]
    for _ in range(K['boot']['tautPasses']):
        BG.taubin(bm, free)
        for v in bm.verts:
            hit, normal, _, _ = _sb.find_nearest(v.co)
            need = K['boot']['sockClear'] if v.co.z > K['sockBottomZ'] - .01 else .0015
            signed = (v.co - hit).dot(normal)
            if signed < need:
                v.co += normal * (need - signed)


bm, built = BG.build(K['boot'], [v.co.copy() for v in skin.data.vertices], weights_of(skin),
                     {g.name: g.index for g in boots.vertex_groups}, collar_z, clear_upper, _sb)
boot_report.update(built)
for s, sx in (('L', 1), ('R', -1)):
    side = [v for v in bm.verts if v.co.x * sx > 0]
    tip_v = min(side, key=lambda v: v.co.y)
    tip = tip_v.co.y
    # rig_geometry needs a stable toe edge; a 1.5 mm cap is invisible but defines the ball-contact point. Only the
    # front-most part is flattened: snapping the upper onto the bumper's tip pushed it through the bumper.
    part_layer = bm.verts.layers.float['fe_boot_part']
    tip_part = round(tip_v[part_layer])
    for v in side:
        if v.co.y < tip + .0015 and round(v[part_layer]) == tip_part:
            v.co.y = tip
    sole = [v for v in side if v.co.z == 0.0]
    boot_report[f'soleVertices_{s}'] = len(sole)
    assert len(sole) >= 3, f'boot {s}: stud tips must give rig_geometry a ground plane'
report['boot'] = boot_report
bm.normal_update()
bm.to_mesh(boots.data); bm.free(); boots.data.update()
studs = boots.data.attributes['fe_boot_part'].data
for p in boots.data.polygons:
    # Studs are moulded cones with crisp edges; smooth shading turned them into rivets. Laces are thin woven tape whose
    # edges are soft, and flat shading drew them as planks.
    p.use_smooth = not all(round(studs[i].value) == BG.STUD for i in p.vertices)
boots.data.materials.append(MATS['boots'])
arm = boots.modifiers.new('Runtime skin', 'ARMATURE'); arm.object = rig

# ---------------- Hair ----------------
hair = duplicate('FE Hair')
bm = bmesh.new(); bm.from_mesh(hair.data); deform = bm.verts.layers.deform.active
top = max(v.co.z for v in bm.verts)
centre = Vector((0, B['head'].head_local.y + K['hairCentreDy'], 0))
# Hairline drop below the crown by azimuth from the face: temples recede, it dips over the ears and down the nape.
HAIRLINE_AZ = [0, 30, 50, 75, 100, 135, 180]
def hairline(co):
    az = abs(math.degrees(math.atan2(co.x - centre.x, -(co.y - centre.y))))
    return top - float(np.interp(az, HAIRLINE_AZ, K['hairlineDrop']))
ears = bm.verts.layers.float['fe_ears']
def in_hair(v):
    # Ears are excluded by their anatomical mask; a head-weight threshold notched the temples.
    return v.co.z > hairline(v.co) and v[ears] < .3
bmesh.ops.delete(bm, geom=[f for f in bm.faces if not all(in_hair(v) for v in f.verts)], context='FACES')
bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
keep_largest(bm)
# Low ear-adjacent head weights punch small holes inside the cut; only the outer hairline may stay open.
bmesh.ops.holes_fill(bm, edges=[e for e in bm.edges if e.is_boundary], sides=30)
bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4])
relax(bm, 6, .4, boundary_factor=.8)
report['hairline'] = {'top': top, 'centreY': centre.y, 'azimuthDeg': HAIRLINE_AZ, 'drop': K['hairlineDrop']}
edge = [v.co.copy() for v in bm.verts if v.is_boundary]
kd = KDTree(len(edge))
for i, p in enumerate(edge):
    kd.insert(p, i)
kd.balance()
fade_layer = bm.verts.layers.float.new('fe_hair_fade')
from mathutils import noise as mnoise
for v in bm.verts:
    line = hairline(v.co)
    rise = max(0., min(1., (v.co.z - line) / max(1e-4, top - line)))
    # Thickness fades to nothing at the hairline so the cut reads as hair growing from skin, not a cap edge.
    # A cut is crisp along the forehead and faded over the temples, sides and nape.
    az = abs(math.degrees(math.atan2(v.co.x - centre.x, -(v.co.y - centre.y))))
    taper = float(np.interp(az, [0, 35, 60], [K['hairTaperFront'], K['hairTaperFront'], K['hairTaper']]))
    fade = max(0., min(1., kd.find(v.co)[2] / taper)) ** .7
    v[fade_layer] = fade
    # Short-back-and-sides: crown volume broken into clumps, sides kept close to the scalp.
    crown = rise ** 1.6
    clump = 1 + K['hairClump'] * crown * mnoise.noise(v.co * 55)
    thickness = (K['hairSideThickness'] + (K['hairTopThickness'] - K['hairSideThickness']) * crown) * clump
    v.co += v.normal * fade * thickness
    v.co.y -= K['hairFringeForward'] * crown * max(0., -(v.co.y - centre.y)) / .1 * fade
relax(bm, 3, .35, boundary_factor=.5)
clear_skin(bm, .0008)
shell_layer = bm.verts.layers.float.new('fe_hair_shell')
shell_source = bm.copy()
finish(hair, bm, 'hair', .0012)
# Shell fur: short hair is a fibre volume, not a surface. Offset copies of the outer hair surface carry strand
# coverage (atlas alpha becomes MSAA coverage in the renderer), so the silhouette and the hairline break up into
# strands instead of reading as a cap. Shells collapse onto the base toward the hairline, where the hair is shortest.
merged = bmesh.new(); merged.from_mesh(hair.data)
for k in range(1, K['hairShells'] + 1):
    sb = shell_source.copy()
    sfade = sb.verts.layers.float['fe_hair_fade']; slayer = sb.verts.layers.float['fe_hair_shell']
    sb.normal_update()
    for v in sb.verts:
        v.co += v.normal * K['hairShellStep'] * k * v[sfade]
        v[slayer] = k / K['hairShells']
    tmp = bpy.data.meshes.new('hair shell'); sb.to_mesh(tmp); sb.free()
    merged.from_mesh(tmp); bpy.data.meshes.remove(tmp)
shell_source.free()
merged.to_mesh(hair.data); merged.free(); hair.data.update()
for p_ in hair.data.polygons:
    p_.use_smooth = True
report['hairShells'] = K['hairShells']
# Relaxed hair faces dip between their vertices on convex scalp; sinking the covered scalp keeps skin from
# showing through while the hairline itself stays flush.
ears_attr = skin.data.attributes['fe_ears'].data
sunk = 0
for v in skin.data.vertices:
    depth = v.co.z - hairline(v.co)
    if depth > 0 and ears_attr[v.index].value < .3:
        v.co -= v.normal * K['scalpSink'] * min(1., depth / .01)
        sunk += 1
skin.data.update()
report['scalpSunkVertices'] = sunk

# ---------------- Hide covered skin ----------------
garments = [jersey, shorts, socks, boots]
hidden = 0
bvhs, kds, outer_faces = [], [], []
for g in garments:
    me = g.data
    bvhs.append(BVHTree.FromPolygons([v.co.copy() for v in me.vertices], [tuple(p.vertices) for p in me.polygons]))
    inner = me.attributes.get('fe_inner')
    # Only the shirt stands off the body far enough to sit beside skin it does not cover (the inner upper arm).
    outer_faces.append(None if inner is None or g is not jersey else
                       [all(inner.data[i].value < .5 for i in p.vertices) for p in me.polygons])
    # Solidified garments have no boundary left, so their openings were recorded before solidify; the boots are
    # never solidified and keep their real boundary.
    if g.name in OPENINGS:
        edge_pts = OPENINGS[g.name]
        if g.name == 'FE Socks':
            # The sock's lower edge sits inside the boot, which covers that skin anyway; keeping skin near it showed the
            # Achilles through the sock above the low collar.
            edge_pts = [p for p in edge_pts if p.z > K['sockBottomZ'] + .05]
    else:
        bm = bmesh.new(); bm.from_mesh(me)
        edge_pts = [v.co.copy() for v in bm.verts if v.is_boundary]
        bm.free()
    report.setdefault('openingVertices', {})[g.name] = len(edge_pts)
    kd = KDTree(max(1, len(edge_pts)))
    for i, p in enumerate(edge_pts):
        kd.insert(p, i)
    # A short sleeve is ~10 cm long: the general margin kept almost all the deltoid under it, which poked through
    # on the arm swing. Sleeve openings keep only a shallow band of skin; the neckline keeps the full margin, or
    # the shirt's inner wall showed through the neck.
    margins = [K['hideEdgeMargin']] * len(edge_pts)
    if g.name == 'FE Jersey':
        # The torso-facing half of a sleeve opening keeps almost no skin: chest skin beside the armpit, kept visible
        # for that opening, poked through the shirt on the arm's backswing.
        sleeve = [(pt, abs(pt[0]) < l['lateral']) for l in OPENING_LOOPS[g.name] if l['lateral'] > .1
                  for pt in l['points']]
        skd = KDTree(max(1, len(sleeve)))
        for i, (pt, _) in enumerate(sleeve):
            skd.insert(Vector(pt), i)
        skd.balance()
        def margin_of(pt):
            if not sleeve:
                return K['hideEdgeMargin']
            _, i, d = skd.find(pt)
            if d > 1e-4:
                return K['hideEdgeMargin']
            return K['hideEdgeMarginUnderarm'] if sleeve[i][1] else K['hideEdgeMarginSleeve']
        margins = [margin_of(pt) for pt in edge_pts]
    kd.balance(); kds.append((kd, len(edge_pts), margins))
covered = np.zeros(len(skin.data.vertices), bool)
arm_groups = {g.index for g in skin.vertex_groups if g.name.startswith(('upper_arm', 'elbow_support', 'forearm'))}
exposed = 0
for v in skin.data.vertices:
    # Skin beside a garment is not skin under it: the inner upper arm lies within reach of the shirt's side panel,
    # and hiding it opened stair-stepped holes below the sleeve. Looking out along the skin normal, a covering
    # garment shows its inner wall first; meeting an outer wall first means the skin is in the open.
    seen = False
    for bvh, outer in zip(bvhs, outer_faces):
        if outer is None:
            continue
        hit = bvh.ray_cast(v.co + v.normal * 1e-4, v.normal, K['hideDistance'])
        # A hit within the shell's own thickness is skin already inside the cloth, not skin in the open.
        if hit[0] is not None and outer[hit[2]] and hit[3] > 2 * K['clothThickness']:
            seen = True; break
    if seen:
        exposed += 1
        continue
    for bvh, (kd, n, margins) in zip(bvhs, kds):
        hit = bvh.find_nearest(v.co, K['hideDistance'])
        if hit[0] is None:
            continue
        if n == 0:
            far_from_edge = True
        else:
            _, i, d = kd.find(v.co)
            # The arm itself hangs beside the shirt's opening when the player stands, which bares its inner side
            # further up than the bind pose does; that skin moves with the sleeve, so it cannot poke through on a swing.
            arm_weight = sum(w.weight for w in v.groups if w.group in arm_groups)
            margin = margins[i]
            if margin < K['hideEdgeMargin']:
                margin = K['hideEdgeMarginArm'] if arm_weight > .6 else margin
            elif arm_weight > .02:
                # Beside the neckline the arm carries skin and shirt by different shares: with the hands on the hips
                # the collarbone's skin came out through the shirt.
                margin = K['hideEdgeMarginNeckArm']
            far_from_edge = d > margin
        if far_from_edge:
            covered[v.index] = True; break
bm = bmesh.new(); bm.from_mesh(skin.data)
doomed = [f for f in bm.faces if all(covered[v.index] for v in f.verts)]
hidden = len(doomed)
bmesh.ops.delete(bm, geom=doomed, context='FACES')
bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
bm.to_mesh(skin.data); bm.free(); skin.data.update()
report['hiddenSkinFaces'] = hidden
report['skinSeenPastGarment'] = exposed

for obj, mod in COLLIDERS:
    obj.modifiers.remove(mod)
bpy.data.objects.remove(body_proxy)
for g in garments + [hair, skin, eyes]:
    longest = max((g.data.vertices[e.vertices[0]].co - g.data.vertices[e.vertices[1]].co).length for e in g.data.edges)
    report[g.name] = {'vertices': len(g.data.vertices), 'triangles': sum(len(p.vertices) - 2 for p in g.data.polygons),
                      'longestEdgeM': longest}
torn = {k: r['longestEdgeM'] for k, r in report.items() if isinstance(r, dict) and r.get('longestEdgeM', 0) >= K['maxEdgeM']}
(C.OUT / 'kit-report.json').write_text(json.dumps(report, indent=2))
# A garment edge this long is a torn spike, never cloth; exporting it would show a needle in game.
if torn:
    bpy.ops.wm.save_as_mainfile(filepath=str(C.OUT / 'kit-failed.blend'))
assert not torn, f'torn garment edges: {torn}'
report['totalTriangles'] = sum(r['triangles'] for k, r in report.items() if isinstance(r, dict) and 'triangles' in r)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(C.OUT / 'kit.blend'))
# The painter measures hem and cuff distances per texel from these rest-pose edges; a vertex attribute is too coarse
# for a 1.5 cm band on cloth with 2-5 cm edges.
(C.OUT / 'kit-openings.json').write_text(json.dumps(OPENING_LOOPS))
(C.OUT / 'kit-report.json').write_text(json.dumps(report, indent=2))
print('KIT_BUILT', json.dumps(report), flush=True)
