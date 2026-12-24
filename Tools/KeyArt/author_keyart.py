"""The game's cover: the manager alone on the pitch at night, seen from behind, with the move he is thinking of drawn in
light on the grass and the shot bending into the top corner. Everything is modelled here except his head, hands and shoes, which come from the player pack.

    blender -b --factory-startup -P Tools/KeyArt/author_keyart.py -- <layout> <out.png> [scale] [samples]

Layouts are in LAYOUTS: one camera per shape of picture, over the same scene.
"""

import math
import random
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector, noise

ROOT = Path(__file__).resolve().parents[2]
SEED = 11

# Metres. The manager stands at the origin looking along -Y at the goal.
GOAL = -31.0
PITCH = (68.0, 105.0)
MIDDLE = GOAL + PITCH[1] / 2

NAVY = (0.006, 0.014, 0.030)
TEAL = (0.020, 0.150, 0.190)
GOLD = (1.0, 0.48, 0.08)
CHALK = (0.85, 0.83, 0.78)

# width, height, camera position, point it looks at, focal length in millimetres on a 36 mm frame, and how much of the
# move's width fits the picture
LAYOUTS = {
    "tall": (1500, 2250, (0.0, 1.75, 1.98), (0.0, -6.0, 0.62), 37, 0.42),
    "poster": (1496, 1792, (0.0, 1.85, 1.98), (0.0, -6.0, 0.62), 35, 0.46),
    "strip": (1840, 860, (0.0, 1.70, 1.98), (2.3, -6.0, 1.68), 34, 0.40),
    "wide": (2464, 1412, (0.0, 1.85, 1.98), (2.0, -6.0, 1.85), 34, 0.46),
    "hero": (3840, 1240, (0.0, 2.6, 2.0), (0.0, -6.0, 2.0), 26, 0.8),
}


def material(name, colour, rough=0.6, emit=0.0, sheen=0.0, metal=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Base Color"].default_value = (*colour, 1)
    p.inputs["Roughness"].default_value = rough
    p.inputs["Metallic"].default_value = metal
    p.inputs["Sheen Weight"].default_value = sheen
    if emit:
        p.inputs["Emission Color"].default_value = (*colour, 1)
        p.inputs["Emission Strength"].default_value = emit
    return m


def mesh(name, verts, faces, mat, smooth=False):
    data = bpy.data.meshes.new(name)
    data.from_pydata([tuple(v) for v in verts], [], faces)
    data.materials.append(mat)
    if smooth:
        data.polygons.foreach_set("use_smooth", [True] * len(data.polygons))
    ob = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(ob)
    return ob


def apply(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    data = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    ob.modifiers.clear()
    ob.data = data


# --------------------------------------------------------------------------------------------- the manager


def rings(sections, sides=96, closed=True):
    """A tube through cross sections of (centre, half width, half depth, axis x, axis y)."""
    verts, faces = [], []
    for centre, a, b, ax, ay in sections:
        for i in range(sides):
            t = 2 * math.pi * i / sides
            # A squarer oval than an ellipse: cloth hangs off the shoulder blades and the chest, not off a cylinder.
            c, s = math.cos(t), math.sin(t)
            k = (abs(c) ** 2.5 + abs(s) ** 2.5) ** (-1 / 2.5)
            verts.append(Vector(centre) + Vector(ax) * (a * c * k) + Vector(ay) * (b * s * k))
    for r in range(len(sections) - 1):
        for i in range(sides):
            j = (i + 1) % sides
            faces.append((r * sides + i, r * sides + j, (r + 1) * sides + j, (r + 1) * sides + i))
    if closed:
        faces.append(tuple(reversed(range(sides))))
        n = (len(sections) - 1) * sides
        faces.append(tuple(n + i for i in range(sides)))
    return verts, faces


def smoothstep(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def interpolate(table, z):
    for (z0, *u), (z1, *v) in zip(table, table[1:]):
        if z0 <= z <= z1:
            t = (z - z0) / (z1 - z0)
            t = t * t * (3 - 2 * t)
            return [p + (q - p) * t for p, q in zip(u, v)]
    return list(table[-1][1:])


def coat(mat):
    # Height, half width, half depth, how far back the centre sits: a knee-length overcoat cut for square shoulders,
    # drawn in at the waist and let out at the hem.
    body = [
        (0.44, 0.300, 0.205, 0.045),
        (0.70, 0.268, 0.180, 0.035),
        (0.98, 0.232, 0.156, 0.025),
        (1.12, 0.214, 0.146, 0.020),
        (1.28, 0.226, 0.150, 0.022),
        (1.40, 0.240, 0.138, 0.020),
        (1.455, 0.226, 0.112, 0.014),
        (1.492, 0.140, 0.092, 0.006),
        (1.54, 0.082, 0.080, 0.000),
    ]
    sections = []
    for i in range(110):
        z = 0.44 + (1.54 - 0.44) * i / 109
        a, b, back = interpolate(body, z)
        sections.append(((0, back, z), a, b, (1, 0, 0), (0, 1, 0)))
    parts = [mesh("torso", *rings(sections), mat)]

    for side in (-1, 1):
        # Shoulder, elbow pushed out and back, wrist into the pocket.
        path = [
            Vector((side * 0.150, 0.014, 1.425)),
            Vector((side * 0.216, 0.018, 1.398)),
            Vector((side * 0.258, 0.042, 1.290)),
            Vector((side * 0.292, 0.082, 1.155)),
            Vector((side * 0.280, 0.030, 1.050)),
            Vector((side * 0.236, -0.045, 0.965)),
            Vector((side * 0.205, -0.085, 0.915)),
        ]
        radii = [0.062, 0.070, 0.066, 0.060, 0.057, 0.055, 0.052]
        pts, rs = [], []
        for k in range(len(path) - 1):
            p0, p1 = path[max(0, k - 1)], path[k]
            p2, p3 = path[k + 1], path[min(len(path) - 1, k + 2)]
            for s in range(14):
                t = s / 14
                pts.append(
                    0.5
                    * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t**3)
                )
                rs.append(radii[k] + (radii[k + 1] - radii[k]) * t)
        sections = []
        for k, p in enumerate(pts):
            d = (pts[min(k + 1, len(pts) - 1)] - pts[max(k - 1, 0)]).normalized()
            ax = d.cross(Vector((0, 1, 0))).normalized()
            ay = ax.cross(d).normalized()
            sections.append((p, rs[k], rs[k], ax, ay))
        parts.append(mesh("sleeve", *rings(sections, 48), mat))

    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    ob = parts[0]
    m = ob.modifiers.new("one cloth", "REMESH")
    m.mode, m.voxel_size = "VOXEL", 0.0065
    m = ob.modifiers.new("ease", "SMOOTH")
    m.factor, m.iterations = 0.5, 16
    apply(ob)

    data = ob.data
    data.update()
    normals = [v.normal.copy() for v in data.vertices]
    elbow = [Vector((s * 0.292, 0.082, 1.155)) for s in (-1, 1)]
    for v, n in zip(data.vertices, normals):
        p = v.co
        x, y, z = p
        d = 0.0
        torso = 1 - smoothstep(0.20, 0.27, abs(x)) * smoothstep(0.90, 1.0, z)
        # Below the waist the cloth falls in soft pipes that open towards the hem.
        fall = 1 - smoothstep(0.55, 1.08, z)
        angle = math.atan2(y - 0.03, x)
        d += torso * fall * 0.017 * (math.sin(angle * 7 + 0.8) + 0.5 * math.sin(angle * 12 + 2.1 + z * 1.5))
        # Pulls run from the shoulder blades to the opposite side of the waist.
        w = smoothstep(1.02, 1.14, z) * (1 - smoothstep(1.34, 1.44, z)) * torso
        q = Vector((x * 5 + (z - 1.2) * 9 * (1 if x > 0 else -1), y * 3, z * 13))
        d += w * 0.013 * noise.noise(q + Vector((3.1, 0, 0)))
        # Rings of slack at the bent elbow.
        for e in elbow:
            r = (p - e).length
            if r < 0.20:
                d += 0.013 * (1 - r / 0.20) * math.sin(38 * (z - e.z) + 5 * y + 3 * noise.noise(p * 9))
        d += 0.0035 * noise.noise(p * 11) + 0.0015 * noise.noise(p * 31)
        # The armhole seam and the yoke across the shoulders.
        hole = 0.196 + 0.10 * (z - 1.40) ** 2
        if 1.20 < z < 1.47:
            d -= 0.006 * math.exp(-(((abs(x) - hole) / 0.006) ** 2))
        if abs(x) < 0.18 and y > 0.02:
            d -= 0.004 * math.exp(-(((z - 1.355 - 0.02 * math.cos(x * 9)) / 0.005) ** 2))
        # The centre seam, and the vent it opens into below the seat.
        if y > 0.05 and z < 1.47:
            d -= 0.0055 * math.exp(-((x / 0.0055) ** 2))
            if z < 0.86:
                lap = 1 - smoothstep(0.60, 0.86, z)
                d += lap * (0.020 if -0.006 < x < 0.075 else 0) * (1 - max(0, x) / 0.075)
        v.co = p + n * d
    data.polygons.foreach_set("use_smooth", [True] * len(data.polygons))
    data.update()

    # The half belt across the small of the back, with its two buttons.
    for z0, h, half, lift in ((1.105, 0.050, 0.120, 0.010),):
        verts, faces = [], []
        n = 40
        for i in range(n + 1):
            x = -half + 2 * half * i / n
            a, b, back = interpolate(body, z0)
            c = x / a
            yy = back + b * (max(0, 1 - abs(c) ** 2.5)) ** (1 / 2.5) + lift
            for dz, dy in ((-h / 2, -0.012), (-h / 2, 0), (h / 2, 0), (h / 2, -0.012)):
                verts.append((x, yy + dy, z0 + dz))
        for i in range(n):
            for k in range(3):
                q = i * 4 + k
                faces.append((q, q + 4, q + 5, q + 1))
        belt = mesh("half belt", verts, faces, mat, True)
        belt.modifiers.new("edge", "BEVEL").width = 0.003
    horn = material("horn", (0.02, 0.014, 0.010), 0.25)
    for x in (-0.095, 0.095):
        a, b, back = interpolate(body, 1.105)
        yy = back + b * (1 - abs(x / a) ** 2.5) ** (1 / 2.5) + 0.012
        bpy.ops.mesh.primitive_cylinder_add(radius=0.013, depth=0.008, location=(x, yy, 1.105), rotation=(math.pi / 2, 0, 0))
        bpy.context.object.data.materials.append(horn)

    # The collar turned up against the night: a band that leans out and dips in front.
    verts, faces = [], []
    n = 80
    profile = [(0.0, 0.0), (0.006, 0.030), (0.012, 0.062), (0.020, 0.090), (0.026, 0.092), (0.020, 0.060), (0.014, 0.0)]
    for i in range(n + 1):
        t = -0.36 * math.pi + (1.72 * math.pi) * i / n
        c, s = math.cos(t), math.sin(t)
        rise = 0.72 + 0.28 * smoothstep(-0.6, 0.7, s)
        for out, up in profile:
            r = 0.083 + out
            verts.append((r * c * 1.02, 0.012 + r * s * 0.98, 1.492 + up * rise + 0.012 * s))
    k = len(profile)
    for i in range(n):
        for j in range(k):
            a, b = i * k + j, i * k + (j + 1) % k
            faces.append((a, a + k, b + k, b))
    mesh("collar", verts, faces, mat, True).modifiers.new("round", "SUBSURF").levels = 2
    return ob


def weave(m):
    tree = m.node_tree
    p = next(n for n in tree.nodes if n.type == "BSDF_PRINCIPLED")
    where = tree.nodes.new("ShaderNodeNewGeometry")
    fluff = tree.nodes.new("ShaderNodeTexNoise")
    fluff.inputs["Scale"].default_value, fluff.inputs["Detail"].default_value = 700, 2
    bump = tree.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value, bump.inputs["Distance"].default_value = 0.25, 0.001
    tree.links.new(where.outputs["Position"], fluff.inputs["Vector"])
    tree.links.new(fluff.outputs[0], bump.inputs["Height"])
    tree.links.new(bump.outputs[0], p.inputs["Normal"])


def legs(mat):
    for side in (-1, 1):
        sections = []
        for i in range(40):
            z = 0.075 + (0.80 - 0.075) * i / 39
            r = 0.072 + 0.030 * (z - 0.07) / 0.73
            slack = 0.006 * math.sin(z * 58 + side) * (1 - smoothstep(0.08, 0.30, z))
            sections.append(((side * (0.125 - 0.01 * z), 0.01, z), r + slack, r * 1.18 + slack, (1, 0, 0), (0, 1, 0)))
        verts, faces = rings(sections, 48)
        mesh("trouser", verts, faces, mat, True)


def head(skin, hair):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(ROOT / "FootballEngine.Client/Assets/MatchViewer/player.glb"))
    new = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in new if o.type == "ARMATURE")
    turn = arm.pose.bones["head"]
    turn.rotation_mode = "XYZ"
    keep = {"FE Skin": skin, "FE Hair buzz": None, "FE Boots": None}
    for ob in new:
        if ob.type != "MESH":
            continue
        if ob.name not in keep:
            bpy.data.objects.remove(ob)
            continue
        apply(ob)
        if ob.name == "FE Skin":
            import bmesh

            bm = bmesh.new()
            bm.from_mesh(ob.data)
            bmesh.ops.delete(bm, geom=[v for v in bm.verts if (ob.matrix_world @ v.co).z < 1.49 or abs((ob.matrix_world @ v.co).x) > 0.11], context="VERTS")
            bm.to_mesh(ob.data)
            ob.data.materials.clear()
            ob.data.materials.append(skin)
        elif ob.name == "FE Boots":
            ob.data.materials.clear()
            ob.data.materials.append(material("shoe", (0.008, 0.007, 0.007), 0.22))
        else:
            scalp = ob
        # He looks a little to his left, towards the move.
        if ob.name != "FE Boots":
            pivot = Vector((0, -0.02, 1.58))
            twist = Matrix.Translation(pivot) @ Matrix.Rotation(math.radians(16), 4, "Z") @ Matrix.Translation(-pivot)
            ob.data.transform(ob.matrix_world)
            ob.matrix_world = Matrix.Identity(4)
            for v in ob.data.vertices:
                w = smoothstep(1.50, 1.60, v.co.z)
                v.co = v.co.lerp(twist @ v.co, w)
    strands(scalp)
    bpy.data.objects.remove(scalp)


def strands(scalp):
    """Hair by hair over the cap of the shaved cut: swept from the crown, long on top and clipped close at the nape."""
    rnd = np.random.default_rng(SEED)
    data = scalp.data
    data.calc_loop_triangles()
    co = np.array([v.co[:] for v in data.vertices])
    no = np.array([v.normal[:] for v in data.vertices])
    tri = np.array([t.vertices[:] for t in data.loop_triangles])
    a, b, c = co[tri[:, 0]], co[tri[:, 1]], co[tri[:, 2]]
    area = np.linalg.norm(np.cross(b - a, c - a), axis=1)
    n, points = 190000, 8
    pick = rnd.choice(len(tri), n, p=area / area.sum())
    u, v = rnd.random(n), rnd.random(n)
    flip = u + v > 1
    u[flip], v[flip] = 1 - u[flip], 1 - v[flip]
    w = np.stack([1 - u - v, u, v], 1)[:, :, None]
    root = (co[tri[pick]] * w).sum(1)
    normal = (no[tri[pick]] * w).sum(1)
    normal /= np.linalg.norm(normal, axis=1, keepdims=True)
    low, high = root[:, 2].min(), root[:, 2].max()
    up = np.clip((root[:, 2] - low) / (high - low), 0, 1)
    # The cap ends in the corners of its triangles; the barber's line is a curve a little above them.
    # It climbs towards the front, clear of the ears.
    front = np.clip((0.035 - root[:, 1]) / 0.06, 0, 1)
    line = 0.20 + 0.30 * front * front * (3 - 2 * front) + rnd.normal(0, 0.018, n)
    keep = up > line
    root, normal, up, n = root[keep], normal[keep], up[keep], int(keep.sum())
    crown = np.array([0.018, root[:, 1].max() - 0.045, high])
    away = root - crown
    # A slight turn round the crown, as hair grows, and gravity below it.
    flow = away + 0.35 * np.stack([-away[:, 1], away[:, 0], 0 * up], 1) + np.array([0, 0, -0.05])
    # Locks: neighbours share a lean, so the hair parts in tufts instead of a fur.
    lock = np.array([noise.noise_vector(Vector(q) * 42)[:] for q in root]) + 0.6 * np.array([noise.noise_vector(Vector(q) * 110)[:] for q in root])
    flow = flow / np.linalg.norm(flow, axis=1, keepdims=True) + 0.85 * lock + rnd.normal(0, 0.12, (n, 3))
    flow -= normal * (flow * normal).sum(1, keepdims=True)
    flow /= np.linalg.norm(flow, axis=1, keepdims=True) + 1e-6
    length = (0.004 + 0.042 * np.clip((up - 0.42) / 0.50, 0, 1) ** 1.35) * rnd.uniform(0.75, 1.1, n)
    t = np.linspace(0, 1, points)[None, :, None]
    rise = (0.62 + 0.5 * lock[:, 0])[:, None, None]
    lift = normal[:, None] * (rise * t - 0.34 * t * t)
    path = root[:, None] - normal[:, None] * 0.001 + (flow[:, None] * t + lift + np.array([0, 0, -0.22]) * t * t) * length[:, None, None]

    hair = bpy.data.hair_curves.new("hair")
    hair.add_curves([points] * n)
    hair.points.foreach_set("position", path.astype(np.float32).ravel())
    radius = np.tile(np.linspace(0.00007, 0.00003, points, dtype=np.float32), n)
    hair.attributes.new("radius", "FLOAT", "POINT").data.foreach_set("value", radius)
    # Opaque fibres: the physical hair shader lets the rim lights through and turns black hair pink.
    m = material("hair", (0.016, 0.011, 0.009), 0.42)
    hair.materials.append(m)
    bpy.context.collection.objects.link(bpy.data.objects.new("hair", hair))


# --------------------------------------------------------------------------------------------- the ground


def bowl():
    """Tiers of seats round the pitch, and the people in them."""
    rnd = random.Random(SEED)
    concrete = material("concrete", (0.030, 0.045, 0.055), 0.9)
    cx, cy = 0.0, MIDDLE
    hx, hy = PITCH[0] / 2 + 8, PITCH[1] / 2 + 7

    def around(offset, steps=360):
        pts = []
        for i in range(steps):
            t = 2 * math.pi * i / steps
            c, s = math.cos(t), math.sin(t)
            k = (abs(c) ** 5 + abs(s) ** 5) ** (-0.2)
            pts.append((cx + (hx + offset) * c * k, cy + (hy + offset) * s * k, math.atan2(s, c)))
        return pts

    rows = []
    z, off = 1.6, 0.0
    for count, rise, gap in ((19, 0.36, 2.6), (9, 0.50, 0)):
        rows.append([(off + 0.8 * r, z + rise * r) for r in range(count + 1)])
        off += 0.8 * count - 3.0
        z += rise * count + gap
    # A ribbon of light along the front of the upper tier.
    ribbon = around(rows[1][0][0] - 0.05, 360)
    n, low = 360, rows[1][0][1] - 1.7
    mesh(
        "ribbon",
        [(x, y, low) for x, y, _ in ribbon] + [(x, y, low + 0.22) for x, y, _ in ribbon],
        [(i, (i + 1) % n, n + (i + 1) % n, n + i) for i in range(n)],
        material("ribbon", (0.10, 0.62, 0.80), emit=3.0),
    )
    crowd = []
    for tier in rows:
        verts, faces = [], []
        steps = 360
        prof = [(tier[0][0], tier[0][1] - 2.6)]
        for (a, za), (b, _) in zip(tier, tier[1:]):
            prof += [(a, za), (b, za)]
        for o, h in prof:
            verts += [(x, y, h) for x, y, _ in around(o, steps)]
        for r in range(len(prof) - 1):
            for i in range(steps):
                j = (i + 1) % steps
                faces.append((r * steps + i, r * steps + j, (r + 1) * steps + j, (r + 1) * steps + i))
        mesh("tier", verts, faces, concrete)
        for o, h in tier[:-1]:
            line = around(o + 0.4, 1440)
            length = rnd.uniform(0, 0.5)
            step = 0.52
            for (x0, y0, _), (x1, y1, _) in zip(line, line[1:] + line[:1]):
                length += math.hypot(x1 - x0, y1 - y0)
                if length >= step:
                    length, step = 0, rnd.uniform(0.46, 0.66)
                    # Nobody behind the camera is ever seen.
                    if y0 < 2 and rnd.random() < 0.93:
                        crowd.append((x0, y0, h, rnd.random()))

    # Six spectators, each a few rounded volumes: at forty metres and out of focus he is shoulders, a head and his arms.
    def limb(a, b, ra, rb, sides=7):
        a, b = Vector(a), Vector(b)
        d = (b - a).normalized()
        u = d.cross(Vector((0.3, 1, 0.1))).normalized()
        w = d.cross(u)
        v, f = [], []
        for t, k in ((0, 0.55), (0.12, 1), (0.88, 1), (1, 0.55)):
            c, q = a.lerp(b, t), (ra + (rb - ra) * t) * k
            v += [c + u * (q * math.cos(2 * math.pi * m / sides)) + w * (q * math.sin(2 * math.pi * m / sides)) for m in range(sides)]
        for n in range(3):
            f += [(n * sides + m, n * sides + (m + 1) % sides, (n + 1) * sides + (m + 1) % sides, (n + 1) * sides + m) for m in range(sides)]
        f += [tuple(reversed(range(sides))), tuple(3 * sides + m for m in range(sides))]
        return v, f

    def person(left, right, lean):
        v, f, skin = [], [], []
        parts = [
            (limb((-0.10, 0, 0.40), (-0.12 + lean, 0, 1.00), 0.13, 0.12), False),
            (limb((0.10, 0, 0.40), (0.12 + lean, 0, 1.00), 0.13, 0.12), False),
            (limb((-0.17 + lean, 0, 1.02), (0.17 + lean, 0, 1.02), 0.085, 0.085), False),
            (limb((lean, 0.01, 1.08), (lean * 1.3, 0.02, 1.36), 0.085, 0.10, 8), True),
        ]
        for side, pose in ((-1, left), (1, right)):
            shoulder = (side * 0.20 + lean, 0.02, 1.02)
            elbow, hand = {
                "down": ((side * 0.27, 0.10, 0.78), (side * 0.16, 0.26, 0.72)),
                "up": ((side * 0.33 + lean, 0.10, 1.24), (side * 0.27 + lean, 0.12, 1.52)),
                "clap": ((side * 0.26, 0.18, 0.90), (side * 0.05, 0.32, 1.08)),
            }[pose]
            parts += [(limb(shoulder, elbow, 0.058, 0.048, 5), False), (limb(elbow, hand, 0.044, 0.050, 5), True)]
        for (pv, pf), bare in parts:
            f += [tuple(k + len(v) for k in face) for face in pf]
            skin += [bare] * len(pf)
            v += pv
        return np.array([tuple(q) for q in v]), f, skin

    people = [
        person("down", "down", 0.0),
        person("up", "up", 0.02),
        person("clap", "clap", -0.02),
        person("down", "up", 0.03),
        person("clap", "clap", 0.03),
        person("down", "down", -0.03),
    ]
    groups = {}
    palette = [((0.42, 0.23, 0.045), 0.34), ((0.03, 0.10, 0.17), 0.36), ((0.30, 0.32, 0.33), 0.16), ((0.02, 0.03, 0.04), 0.14)]
    for x, y, h, u in crowd:
        k, acc = 0, palette[0][1]
        while u > acc and k < len(palette) - 1:
            k += 1
            acc += palette[k][1]
        groups.setdefault(k, []).append((x, y, h + rnd.uniform(-0.06, 0.22), rnd.uniform(0.9, 1.1)))
    bare = material("face", (0.30, 0.17, 0.11), 0.7)
    for k, seated in groups.items():
        verts, faces, skins, base = [], [], [], 0
        for x, y, h, size in seated:
            pv, pf, ps = people[rnd.randrange(len(people))]
            # Everyone faces the middle of the pitch.
            t = math.atan2(MIDDLE - y, -x) - math.pi / 2 + rnd.uniform(-0.3, 0.3)
            c, q = math.cos(t), math.sin(t)
            turned = pv @ np.array([[c, q, 0], [-q, c, 0], [0, 0, 1]])
            verts.append(turned * size + [x, y, h])
            faces += [tuple(i + base for i in f) for f in pf]
            skins += ps
            base += len(pv)
        ob = mesh("crowd", np.concatenate(verts).tolist(), faces, material(f"crowd {k}", palette[k][0], 0.8), True)
        ob.data.materials.append(bare)
        ob.data.polygons.foreach_set("material_index", np.array(skins, np.int32))

    # Phones held up: the points of light that turn into discs behind him.
    glow = material("phone", (1.0, 0.86, 0.62), emit=12)
    verts, faces = [], []
    for x, y, h, _ in rnd.sample(crowd, 190):
        s, n = rnd.uniform(0.02, 0.05), len(verts)
        verts += [(x - s, y + 0.3, h + 1.3), (x + s, y + 0.3, h + 1.3), (x + s, y + 0.3, h + 1.3 + 2 * s), (x - s, y + 0.3, h + 1.3 + 2 * s)]
        faces.append((n, n + 1, n + 2, n + 3))
    mesh("phones", verts, faces, glow)

    # The roof's front edge and its floodlights.
    dark = material("roof", (0.010, 0.016, 0.022), 0.7)
    front, back = around(rows[-1][-1][0] - 9, 240), around(rows[-1][-1][0] + 4, 240)
    top = rows[-1][-1][1] + 1.6
    verts = [(x, y, top) for x, y, _ in front] + [(x, y, top - 1.2) for x, y, _ in front] + [(x, y, top + 3) for x, y, _ in back] + [(x, y, top - 12) for x, y, _ in back]
    n = 240
    faces = []
    for i in range(n):
        j = (i + 1) % n
        faces += [(i, j, n + j, n + i), (i, j, 2 * n + j, 2 * n + i), (2 * n + i, 2 * n + j, 3 * n + j, 3 * n + i)]
    mesh("roof", verts, faces, dark)
    return front, top


def floodlights(front, top):
    lamp = material("lamp", (1.0, 0.93, 0.80), emit=60)
    verts, faces = [], []
    banks = []
    for i, (x, y, _) in enumerate(front):
        if y > -20 or i % 14 > 6:
            continue
        n = len(verts)
        for dx, dz in ((-0.45, 0), (0.45, 0), (0.45, 0.8), (-0.45, 0.8)):
            verts.append((x + dx, y + 0.4, top - 1.3 + dz))
        faces.append((n, n + 1, n + 2, n + 3))
        if i % 14 == 3:
            banks.append((x, y, top - 1))
    mesh("lamps", verts, faces, lamp)
    return banks


def pitch():
    grass = bpy.data.materials.new("grass")
    grass.use_nodes = True
    tree = grass.node_tree
    p = next(n for n in tree.nodes if n.type == "BSDF_PRINCIPLED")
    p.inputs["Roughness"].default_value = 0.95
    p.inputs["Specular IOR Level"].default_value = 0.08
    geo = tree.nodes.new("ShaderNodeNewGeometry")
    split = tree.nodes.new("ShaderNodeSeparateXYZ")
    tree.links.new(geo.outputs["Position"], split.inputs[0])
    # Mowing stripes 5.25 m wide.
    div = tree.nodes.new("ShaderNodeMath")
    div.operation, div.inputs[1].default_value = "DIVIDE", 10.5
    tree.links.new(split.outputs["Y"], div.inputs[0])
    frac = tree.nodes.new("ShaderNodeMath")
    frac.operation = "FRACT"
    tree.links.new(div.outputs[0], frac.inputs[0])
    step = tree.nodes.new("ShaderNodeMath")
    step.operation, step.inputs[1].default_value = "GREATER_THAN", 0.5
    tree.links.new(frac.outputs[0], step.inputs[0])
    nz = tree.nodes.new("ShaderNodeTexNoise")
    nz.inputs["Scale"].default_value = 60
    nz.inputs["Detail"].default_value = 6
    tree.links.new(geo.outputs["Position"], nz.inputs["Vector"])
    a = tree.nodes.new("ShaderNodeMix")
    a.data_type = "RGBA"
    a.inputs[6].default_value = (0.004, 0.030, 0.030, 1)
    a.inputs[7].default_value = (0.008, 0.055, 0.048, 1)
    tree.links.new(step.outputs[0], a.inputs[0])
    b = tree.nodes.new("ShaderNodeMix")
    b.data_type, b.blend_type = "RGBA", "MULTIPLY"
    b.inputs[0].default_value = 0.75
    tree.links.new(a.outputs[2], b.inputs[6])
    tree.links.new(nz.outputs[0], b.inputs[7])
    tree.links.new(b.outputs[2], p.inputs["Base Color"])
    bump = tree.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.6
    bump.inputs["Distance"].default_value = 0.02
    tree.links.new(nz.outputs[0], bump.inputs["Height"])
    tree.links.new(bump.outputs[0], p.inputs["Normal"])
    mesh("grass", [(-70, 80, 0), (70, 80, 0), (70, -60, 0), (-70, -60, 0)], [(0, 1, 2, 3)], grass)
    tufts(grass_blade())

    chalk = material("chalk", CHALK, 0.8)
    half = PITCH[0] / 2
    lines = [((-half, GOAL), (half, GOAL)), ((-half, GOAL), (-half, GOAL + PITCH[1])), ((half, GOAL), (half, GOAL + PITCH[1]))]
    for depth, wide in ((16.5, 20.15), (5.5, 9.16)):
        f = GOAL + depth
        lines += [((-wide, GOAL), (-wide, f)), ((-wide, f), (wide, f)), ((wide, f), (wide, GOAL))]
    for a_, b_ in lines:
        stroke([Vector((*a_, 0.006)), Vector((*b_, 0.006))], 0.12, chalk)
    # The arc of the penalty area, and the spot.
    spot = GOAL + 11
    reach = math.acos(5.5 / 9.15)
    arc = np.linspace(math.pi / 2 - reach, math.pi / 2 + reach, 40)
    stroke([Vector((9.15 * math.cos(t), spot + 9.15 * math.sin(t), 0.006)) for t in arc], 0.12, chalk)
    stroke([Vector((0, spot - 0.11, 0.006)), Vector((0, spot + 0.11, 0.006))], 0.22, chalk)
    goal_frame()


def tube(points, radius, mat, name="tube"):
    curve = bpy.data.curves.new(name, "CURVE")
    curve.dimensions, curve.bevel_depth, curve.bevel_resolution = "3D", radius, 3
    line = curve.splines.new("POLY")
    line.points.add(len(points) - 1)
    for i, q in enumerate(points):
        line.points[i].co = (*q, 1)
    curve.materials.append(mat)
    ob = bpy.data.objects.new(name, curve)
    bpy.context.collection.objects.link(ob)
    return ob


def goal_frame():
    white = material("frame", (0.9, 0.9, 0.88), 0.3, emit=0.25)
    cord = material("net", (0.8, 0.85, 0.88), 0.7, emit=0.10)
    w, h, back = 3.66 + 0.06, 2.44 + 0.06, 2.0
    tube([(-w, GOAL, 0), (-w, GOAL, h), (w, GOAL, h), (w, GOAL, 0)], 0.06, white, "frame")

    def sheet(corner, u, v, nu, nv):
        """Cords of a net panel, sagging a little between its edges."""
        def at(a, b):
            q = Vector(corner) + Vector(u) * a + Vector(v) * b
            sag = math.sin(math.pi * a) * math.sin(math.pi * b)
            return q + Vector((0, -0.16 * sag, -0.05 * sag))

        for i in range(nu + 1):
            tube([at(i / nu, k / 12) for k in range(13)], 0.007, cord, "cord")
        for i in range(nv + 1):
            tube([at(k / 24, i / nv) for k in range(25)], 0.007, cord, "cord")

    sheet((-w, GOAL - back, 0), (2 * w, 0, 0), (0, 0, h), 50, 17)
    sheet((-w, GOAL, h), (2 * w, 0, 0), (0, -back, 0), 50, 14)
    for x in (-w, w):
        sheet((x, GOAL, 0), (0, -back, 0), (0, 0, h), 14, 17)


def grass_blade():
    m = material("blade", (0.010, 0.070, 0.056), 0.55)
    return m


def tufts(mat):
    """Blades near the camera, so that the ground he stands on is grass and not paint."""
    rnd = np.random.default_rng(SEED)
    n = 420000
    # Denser near him, thinning out to twelve metres.
    y = 3.0 - 15.0 * rnd.random(n) ** 1.6
    x = (rnd.random(n) - 0.5) * (5 + 1.1 * (4.5 - y))
    h = rnd.uniform(0.018, 0.040, n)
    a = rnd.random(n) * 2 * np.pi
    lean = rnd.normal(0, 0.014, (n, 2))
    w = 0.0022
    base = np.stack([x, y, np.zeros(n)], 1)
    side = np.stack([np.cos(a) * w, np.sin(a) * w, np.zeros(n)], 1)
    tip = base + np.concatenate([lean, h[:, None]], 1)
    verts = np.stack([base - side, base + side, tip], 1).reshape(-1, 3)
    data = bpy.data.meshes.new("blades")
    data.vertices.add(3 * n)
    data.vertices.foreach_set("co", verts.astype(np.float32).ravel())
    data.loops.add(3 * n)
    data.loops.foreach_set("vertex_index", np.arange(3 * n, dtype=np.int32))
    data.polygons.add(n)
    data.polygons.foreach_set("loop_start", np.arange(0, 3 * n, 3, dtype=np.int32))
    data.update(calc_edges=True)
    data.materials.append(mat)
    bpy.context.collection.objects.link(bpy.data.objects.new("blades", data))


def stroke(points, width, mat, taper=None):
    """A flat ribbon on the ground through the points."""
    verts, faces = [], []
    n = len(points)
    for i, p in enumerate(points):
        d = points[min(i + 1, n - 1)] - points[max(i - 1, 0)]
        side = Vector((-d.y, d.x, 0)).normalized()
        w = width / 2 * (taper(i / (n - 1)) if taper else 1)
        verts += [p - side * w, p + side * w]
    faces = [(2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2) for i in range(n - 1)]
    return mesh("stroke", verts, faces, mat)


# --------------------------------------------------------------------------------------------- the move


def bezier(a, b, c, d, n=90):
    return [a * (1 - t) ** 3 + b * 3 * t * (1 - t) ** 2 + c * 3 * t * t * (1 - t) + d * t**3 for t in np.linspace(0, 1, n)]


def move(squeeze):
    gold = material("gold light", (1.0, 0.46, 0.06), emit=2.6)
    soft = material("chalk light", (0.75, 0.92, 1.0), emit=1.3)
    V = lambda x, y, z=0.03: Vector((-x * squeeze, -y, z))
    ours = [V(-3.3, 6.6), V(4.6, 10.5), V(-6.2, 15.0), V(6.8, 20.0)]
    theirs = [V(0.6, 12.4), V(-2.2, 19.0), V(2.4, 23.5), V(10.6, 15.5), V(-9.8, 20.5), V(-0.6, 29.6)]

    def ring(c, r, w, mat):
        stroke([c + Vector((r * math.cos(t), r * math.sin(t), 0)) for t in np.linspace(0, 2 * math.pi, 73)], w, mat)

    for c in ours:
        ring(c, 0.46, 0.09, gold)
        ring(c, 0.10, 0.20, gold)
    for c in theirs:
        for a in (math.pi / 4, 3 * math.pi / 4):
            d = Vector((math.cos(a), math.sin(a), 0)) * 0.45
            stroke([c - d, c + d], 0.11, soft)

    def arrow(points, width, mat):
        stroke(points, width, mat)
        tip, d = points[-1], (points[-1] - points[-6]).normalized()
        s = Vector((-d.y, d.x, 0))
        mesh("head", [tip + d * 5.5 * width, tip + s * 2.6 * width, tip - s * 2.6 * width], [(0, 1, 2)], mat)

    def between(a, b, bend, mat, width=0.085):
        d = (b - a).normalized()
        s = Vector((-d.y, d.x, 0))
        a, b = a + d * 0.9, b - d * 1.5
        m = (a + b) / 2 + s * bend
        arrow(bezier(a, a.lerp(m, 0.7), b.lerp(m, 0.7), b), width, mat)

    between(ours[0], ours[1], -0.9, gold)
    between(ours[1], ours[2], 1.2, gold)
    between(ours[2], ours[3], -1.5, gold)

    # The finish leaves the ground: the strike that bends into the far corner, the same line as the game's icon.
    a = ours[3]
    corner = Vector((3.15, GOAL - 0.35, 2.05))
    path = bezier(a + Vector((0, 0, 0.15)), V(10.5, 26.0, 3.4), V(4.5, 31.0, 5.2), corner, 160)
    strike = tube(path, 0.085, material("strike", (1.0, 0.42, 0.05), emit=7), "strike")
    for i, q in enumerate(strike.data.splines[0].points):
        q.radius = 0.35 + 0.65 * i / len(path)
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.27, location=corner, segments=48, ring_count=24)
    bpy.context.object.data.materials.append(material("strike ball", (1.0, 0.80, 0.42), emit=14))
    light("POINT", corner + Vector((0, 0.5, 0)), corner, 260, GOLD)


# --------------------------------------------------------------------------------------------- light and lens


def beams(banks):
    """Haze lit by each bank: a soft card per beam, additive, because a volume costs minutes and shows no more."""
    m = bpy.data.materials.new("beam")
    m.use_nodes = True
    tree = m.node_tree
    tree.nodes.clear()
    out = tree.nodes.new("ShaderNodeOutputMaterial")
    add = tree.nodes.new("ShaderNodeAddShader")
    clear = tree.nodes.new("ShaderNodeBsdfTransparent")
    glow = tree.nodes.new("ShaderNodeEmission")
    glow.inputs["Color"].default_value = (0.55, 0.80, 0.90, 1)
    attr = tree.nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "haze"
    mul = tree.nodes.new("ShaderNodeMath")
    mul.operation, mul.inputs[1].default_value = "MULTIPLY", 0.55
    tree.links.new(attr.outputs["Fac"], mul.inputs[0])
    tree.links.new(mul.outputs[0], glow.inputs["Strength"])
    tree.links.new(clear.outputs[0], add.inputs[0])
    tree.links.new(glow.outputs[0], add.inputs[1])
    tree.links.new(add.outputs[0], out.inputs["Surface"])
    for x, y, z in banks:
        aim = Vector((x * 0.3, -12, 0))
        start = Vector((x, y, z))
        d = aim - start
        side = d.cross(Vector((0, 1, 0.3))).normalized()
        verts, faces, haze = [], [], []
        N, M = 24, 16
        for i in range(N + 1):
            t = i / N
            half = 1.2 + 13 * t
            for j in range(M + 1):
                u = 2 * j / M - 1
                verts.append(start + d * t + side * half * u)
                haze.append(max(0, 1 - u * u) ** 2 * (1 - t) ** 1.7)
        for i in range(N):
            for j in range(M):
                q = i * (M + 1) + j
                faces.append((q, q + 1, q + M + 2, q + M + 1))
        ob = mesh("beam", verts, faces, m)
        a = ob.data.attributes.new("haze", "FLOAT", "POINT")
        a.data.foreach_set("value", haze)
        ob.visible_shadow = ob.visible_diffuse = ob.visible_glossy = False


def light(kind, location, target, energy, colour, size=1.0):
    data = bpy.data.lights.new(kind, kind)
    data.energy, data.color = energy, colour
    if kind == "AREA":
        data.size = size
    ob = bpy.data.objects.new(kind, data)
    ob.location = location
    ob.rotation_euler = (Vector(target) - Vector(location)).to_track_quat("-Z", "Y").to_euler()
    bpy.context.collection.objects.link(ob)
    return ob


def lighting():
    world = bpy.data.worlds.new("night")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = next(n for n in world.node_tree.nodes if n.type == "BACKGROUND")
    bg.inputs[0].default_value = (0.010, 0.030, 0.045, 1)
    bg.inputs[1].default_value = 0.35
    # Two hard rims from the far corners cut him out of the dark: cold from the stands, warm from the side of the shot.
    light("AREA", (5.5, -7, 5.5), (0, 0, 1.35), 5200, (0.55, 0.84, 1.0), 1.6)
    light("AREA", (-5.5, -6.5, 4.5), (0, 0, 1.35), 4600, (1.0, 0.66, 0.30), 1.6)
    # A breath of sky from behind the camera keeps the back of the coat from going to black.
    light("AREA", (2.5, 6.5, 5.0), (0, 0, 1.2), 34, (0.42, 0.70, 0.88), 3.0)
    for x in (-24, 0, 24):
        light("AREA", (x, GOAL - 8, 26), (x * 0.3, -14, 0), 3000, (0.80, 0.95, 1.0), 10)
    light("AREA", (0, 10, 34), (0, GOAL - 16, 9), 6000, (0.22, 0.60, 0.95), 24)


def finish(path):
    """What a lens and a print would add: light bleeding round the lamps, darker corners and a fine grain."""
    image = bpy.data.images.load(path)
    w, h = image.size
    px = np.empty(w * h * 4, np.float32)
    image.pixels.foreach_get(px)
    rgb = px.reshape(h, w, 4)[..., :3]
    fy, fx = np.fft.fftfreq(h)[:, None], np.fft.rfftfreq(w)[None, :]
    bright = np.clip(rgb - 0.62, 0, None) * 1.8
    bloom = np.zeros_like(rgb)
    # Share of the picture's height, and strength: a tight halo, a glow and a veil.
    for size, gain in ((0.004, 0.55), (0.016, 0.45), (0.060, 0.40)):
        blur = np.exp(-2 * (np.pi * size * h) ** 2 * (fx**2 + fy**2))
        for c in range(3):
            bloom[..., c] += gain * np.fft.irfft2(np.fft.rfft2(bright[..., c]) * blur, s=(h, w))
    bloom = np.clip(bloom * np.array([1.0, 0.80, 0.55]), 0, 1)
    rgb = 1 - (1 - np.clip(rgb, 0, 1)) * (1 - bloom)
    # The print: deeper shadows leaning to blue, and a little more colour everywhere.
    rgb = rgb + 0.30 * (rgb * rgb * (3 - 2 * rgb) - rgb)
    grey = rgb.mean(axis=2, keepdims=True)
    rgb = np.clip(grey + 1.22 * (rgb - grey), 0, 1)
    rgb = rgb * (1 - 0.25 * (1 - grey) * np.array([1.0, 0.35, 0.0]))
    y, x = np.mgrid[-1 : 1 : h * 1j, -1 : 1 : w * 1j]
    rgb *= (1 - 0.42 * np.clip((x**2 + y**2) / 2, 0, 1) ** 1.3)[..., None]
    rgb += np.random.default_rng(SEED).normal(0, 0.007, (h, w, 1))
    out = np.ones((h, w, 4), np.float32)
    out[..., :3] = np.clip(rgb, 0, 1)
    image.pixels.foreach_set(out.ravel())
    image.filepath_raw, image.file_format = path, "PNG"
    image.save()


def render(layout, out, scale, samples):
    w, h, eye, target, lens, _ = LAYOUTS[layout]
    cam = bpy.data.cameras.new("camera")
    cam.lens, cam.sensor_width, cam.sensor_fit = lens, 36, "HORIZONTAL" if w > h else "VERTICAL"
    cam.dof.use_dof, cam.dof.aperture_fstop = True, 2.0
    cam.dof.focus_distance = (Vector(eye) - Vector((0, 0.15, 1.3))).length
    ob = bpy.data.objects.new("camera", cam)
    ob.location = eye
    ob.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat("-Z", "Y").to_euler()
    bpy.context.collection.objects.link(ob)
    s = bpy.context.scene
    s.camera = ob
    s.render.engine = "CYCLES"
    s.cycles.samples, s.cycles.use_denoising = samples, True
    s.cycles.max_bounces, s.cycles.transparent_max_bounces = 5, 24
    s.cycles.sample_clamp_indirect = 4
    s.render.resolution_x, s.render.resolution_y = int(w * scale), int(h * scale)
    s.render.resolution_percentage = 100
    s.view_settings.view_transform = "AgX"
    s.view_settings.look = "AgX - Medium High Contrast"
    s.render.image_settings.file_format = "PNG"
    s.render.filepath = out
    bpy.ops.render.render(write_still=True)
    finish(out)


def main():
    args = sys.argv[sys.argv.index("--") + 1 :]
    layout, out = args[0], str(Path(args[1]).resolve())
    scale = float(args[2]) if len(args) > 2 else 1.0
    samples = int(args[3]) if len(args) > 3 else 256
    bpy.ops.wm.read_factory_settings(use_empty=True)
    wool = material("wool", (0.030, 0.036, 0.050), 0.85, sheen=0.35)
    weave(wool)
    coat(wool)
    legs(material("trousers", (0.010, 0.012, 0.016), 0.8, sheen=0.2))
    head(material("skin", (0.42, 0.22, 0.14), 0.45), None)
    pitch()
    front, top = bowl()
    beams(floodlights(front, top))
    move(LAYOUTS[layout][5])
    lighting()
    render(layout, out, scale, samples)


main()
