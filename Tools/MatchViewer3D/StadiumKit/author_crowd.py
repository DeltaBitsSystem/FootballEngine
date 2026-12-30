"""Author the stadium's spectators from the player pack, in batch.

    blender -b --factory-startup --python Tools/MatchViewer3D/StadiumKit/author_crowd.py -- \
        FootballEngine.Client/Assets/MatchViewer/player.glb \
        FootballEngine.Client/Assets/MatchViewer/crowd.bin

Output is a ChunkFile (magic FECRWD02, content version 1): chunks VARS, VERT and INDX, see
FootballEngine.Match3D/ViewerMesh.fs. Run it again after every change to the player pack: spectators wear the pack's
heads, hair and cloth and sample its atlas, so a new atlas layout leaves an old crowd wearing scraps of it.

Twelve people (PEOPLE below), eight men and four women, the seated before those on their feet. Each has a build, a haircut, a pose and, for some, long sleeves.
An athlete's kit does not dress a spectator, so the shirt is loosened over the build and the shorts and socks give way to
trousers grown from the legs. Three levels of detail per person, each reduced to a triangle budget.
"""

import hashlib
import math
import pathlib
import struct
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.interpolate import poly_3d_calc

MAGIC = b"FECRWD02"
CONTENT_VERSION = 1
CONTAINER_VERSION = 1

SHIRT, TROUSERS, SKIN, HAIR, SHOES, EYES = 16, 17, 19, 20, 21, 23

# Triangles per part at each level: the face and hands carry a close-up, the outline the middle distance, and a far
# spectator is a dozen pixels. The renderer changes level at the seat's distances (stadium-kit.json).
BUDGET = [
    {"head": 900, "arms": 320, SHIRT: 460, TROUSERS: 420, HAIR: 820, SHOES: 120, EYES: 120, "sleeve": 220, "beard": 200},
    {"head": 150, "arms": 70, SHIRT: 110, TROUSERS: 110, HAIR: 110, SHOES: 40, "sleeve": 56, "beard": 40},
    {"head": 24, "arms": 24, SHIRT: 34, TROUSERS: 30, HAIR: 16, "sleeve": 16},
]

# The seat pan's height above the tread and how far in front of the seat's origin a standing spectator's feet are.
SEAT_HEIGHT, STAND_FORWARD = 0.44, 0.27

# Arm directions are (outward, forward, up) for the upper arm and the forearm. 'belly' is metres of extra waist,
# 'width' scales the frame. A fan is a slighter figure than the athlete he is built from.
LAP = ((0.14, 0.24, -0.96), (-0.20, 0.92, -0.34))
CROSSED = ((0.12, 0.35, -0.92), (-0.88, 0.42, 0.10))
KNEES = ((0.12, 0.62, -0.76), (-0.30, 0.86, -0.42))
CLAP = ((0.20, 0.52, -0.80), (-0.62, 0.62, 0.50))
PHONE = ((0.10, 0.55, -0.82), (-0.42, 0.62, 0.66))
FISTS = ((0.52, 0.18, 0.84), (-0.10, 0.12, 0.98))
WIDE = ((0.80, 0.10, 0.58), (0.18, 0.16, 0.96))
PEOPLE = [
    dict(hair="short", arms=(LAP, LAP), torso=4, head=4, legs=6, belly=0.030, width=0.96),
    dict(hair="fade", arms=(CROSSED, CROSSED), torso=1, head=-6, legs=10, belly=0.045, width=1.0, beard="full"),
    dict(hair="buzz", arms=(KNEES, KNEES), torso=17, head=3, legs=9, belly=0.015, width=0.95, sleeves=True),
    dict(hair="medium", arms=(LAP, PHONE), torso=5, head=-9, legs=1, belly=0.0, width=0.90, female=True),
    dict(hair="bun", arms=(CLAP, CLAP), torso=8, head=2, legs=2, belly=0.005, width=0.90, female=True, sleeves=True),
    dict(hair="shaved", arms=(CROSSED, KNEES), torso=9, head=11, legs=11, belly=0.065, width=1.04, beard="short"),
    dict(hair="ponytail", arms=(PHONE, LAP), torso=6, head=8, legs=2, belly=0.010, width=0.91, female=True),
    dict(hair="afro", arms=(LAP, KNEES), torso=12, head=-13, legs=8, belly=0.010, width=0.94, sleeves=True),
    dict(hair="curly", arms=(FISTS, FISTS), torso=-3, head=0, legs=7, belly=0.020, width=0.95, standing=True),
    dict(hair="short", arms=(CLAP, CLAP), torso=3, head=6, legs=5, belly=0.050, width=1.02, standing=True, sleeves=True,
         beard="short"),
    dict(hair="medium", arms=(WIDE, FISTS), torso=-2, head=-4, legs=4, belly=0.0, width=0.90, female=True, standing=True),
    dict(hair="quiff", arms=(WIDE, WIDE), torso=1, head=9, legs=9, belly=0.030, width=0.99, standing=True),
]


def rot_x(deg):
    return Matrix.Rotation(math.radians(deg), 3, "X")


def rot_y(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Y")


def rot_z(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Z")


def smooth(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def pose(armature, person):
    """Pose the rig by world-space rotations (forward is -Y, up +Z, the left side +X)."""
    bones = armature.data.bones
    rest = {b.name: b.matrix_local.to_3x3() for b in bones}
    parent_of = {b.name: b.parent.name if b.parent else None for b in bones}
    bpy.context.view_layer.objects.active = armature
    bpy.ops.object.mode_set(mode="POSE")
    for pb in armature.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    standing = person.get("standing", False)
    torso, spread = person["torso"], person["legs"]
    thigh = 0.0 if standing else -84.0
    # Feet rest back under the seat: stretched out, the front row's went through the wall it sits behind.
    shin = 0.0 if standing else 20.0
    world = {
        "pelvis": rot_x(0.0 if standing else -4.0),
        "spine": rot_x(torso * 0.5),
        "chest": rot_x(torso),
        "neck": rot_x(torso * 0.4) @ rot_z(person["head"] * 0.4),
        "head": rot_x(torso * 0.15) @ rot_z(person["head"]),
        "clavicle.L": rot_x(torso),
        "clavicle.R": rot_x(torso),
        "thigh.L": rot_z(spread) @ rot_x(thigh) @ rot_y(-spread if standing else 0.0),
        "thigh.R": rot_z(-spread) @ rot_x(thigh) @ rot_y(spread if standing else 0.0),
        "shin.L": rot_z(spread * 0.6) @ rot_x(shin),
        "shin.R": rot_z(-spread * 0.6) @ rot_x(shin),
        "foot.L": rot_z(spread),
        "foot.R": rot_z(-spread),
    }
    for (side, sign), (upper, fore) in zip((("L", 1.0), ("R", -1.0)), person["arms"]):
        shoulder, elbow, wrist = (bones[f"{b}.{side}"].head_local for b in ("upper_arm", "forearm", "hand"))
        aim = lambda v: Vector((sign * v[0], -v[1], v[2])).normalized()
        world[f"upper_arm.{side}"] = (elbow - shoulder).normalized().rotation_difference(aim(upper)).to_matrix()
        world[f"forearm.{side}"] = (wrist - elbow).normalized().rotation_difference(aim(fore)).to_matrix()
        world[f"hand.{side}"] = world[f"forearm.{side}"]
        if upper[2] > 0.3:
            # A raised arm brings its shoulder up with it.
            world[f"clavicle.{side}"] = rot_y(-sign * 16.0) @ world[f"clavicle.{side}"]

    order = [b.name for b in bones if b.name in world]
    for name in order:
        parent = world.get(parent_of[name], Matrix.Identity(3))
        r = rest[name]
        armature.pose.bones[name].rotation_quaternion = (r.inverted() @ parent.inverted() @ world[name] @ r).to_quaternion()
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.update()


FLIP = Matrix.Rotation(math.pi, 4, "Z")


def posed(obj, welded=True):
    """The object's posed surface facing +Y, with its vertices' rest height and the bone that owns each."""
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = evaluated.to_mesh()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    evaluated.to_mesh_clear()
    names = [g.name for g in obj.vertex_groups]
    rest_z = bm.verts.layers.float.new("rest_z")
    owner = bm.verts.layers.string.new("owner")
    tucked = bm.verts.layers.float.new("tucked")
    tuck = obj.data.attributes.get("_TUCK")
    bm.verts.ensure_lookup_table()
    for v, source in zip(bm.verts, obj.data.vertices):
        v[rest_z] = (obj.matrix_world @ source.co).z
        groups = [(g.weight, names[g.group]) for g in source.groups]
        v[owner] = (max(groups)[1] if groups else "").encode()
        if tuck is not None:
            v[tucked] = float(tuck.data[v.index].value)
    bmesh.ops.transform(bm, matrix=FLIP @ obj.matrix_world, verts=bm.verts)
    if welded:
        # glTF splits vertices along texture seams; smoothing or reducing them split tears the cloth open there.
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0002)
    bm.normal_update()
    return bm, rest_z, owner, tucked


def drop(bm, dead):
    dead = [v for v in bm.verts if dead(v)]
    bmesh.ops.delete(bm, geom=dead, context="VERTS")


def relax(bm, rounds):
    for _ in range(rounds):
        bmesh.ops.smooth_vert(bm, verts=bm.verts, factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bm.normal_update()


def unline(cloth, garment, skin):
    """Takes the lining out of a posed garment. Loosened along its own normals the lining went into the neck, and reducing
    two walls a few millimetres apart let one break through the other.

    The walls meet only in the sharp turn at each opening, so cutting there parts them; the athlete's body, unposed and
    with its arms clear of the chest, tells which is which."""
    rest = bmesh.new()
    rest.from_mesh(garment.data)
    bmesh.ops.remove_doubles(rest, verts=rest.verts, dist=0.0002)
    rest.normal_update()
    # The posed copy went through the same steps, so its faces come in the same order.
    assert len(rest.faces) == len(cloth.faces)
    body = BVHTree.FromPolygons([v.co for v in skin.data.vertices], [p.vertices for p in skin.data.polygons])
    rest.faces.index_update()
    waiting, lining = set(rest.faces), []
    while waiting:
        wall, frontier = [], [waiting.pop()]
        while frontier:
            face = frontier.pop()
            wall.append(face)
            for edge in face.edges:
                for other in edge.link_faces:
                    if other in waiting and face.normal.dot(other.normal) > 0.5:
                        waiting.discard(other)
                        frontier.append(other)
        inward = sum(f.calc_area() * (1 if f.normal.dot(body.find_nearest(f.calc_center_median())[1]) < 0 else -1)
                     for f in wall)
        # The rim leaves crumbs of a few faces, which stay as the hem's edge.
        if inward > 0 and len(wall) > len(rest.faces) / 4:
            lining += [f.index for f in wall]
    assert lining, garment.name
    rest.free()
    cloth.faces.ensure_lookup_table()
    bmesh.ops.delete(cloth, geom=[cloth.faces[i] for i in lining], context="FACES")
    drop(cloth, lambda v: not v.link_faces)
    cloth.normal_update()


def flat_cloth(bm, faces):
    """Texture coordinates on one flat place of the shorts' cloth, for surfaces the athlete does not have."""
    uv = bm.loops.layers.uv.active
    for face in faces:
        for loop in face.loops:
            loop[uv].uv = (0.25 + 0.115 + loop.vert.co.x * 0.004, 1 - (0.09 + loop.vert.co.z * 0.004))


def trousers(armature, shorts, skin, standing):
    """The shorts carried on as trouser legs to the shoe. The athlete has no shins under his socks to grow them from."""
    bm, rest_z, *_ = posed(shorts)
    unline(bm, shorts, skin)
    # Only the seat of the shorts: their wide mouths would show as a second pair over the trousers. Sitting folds them
    # up at the hip, where what is left of the legs stood out of the lap through the shirt.
    drop(bm, lambda v: v[rest_z] < (0.79 if standing else 0.88))
    flat_cloth(bm, bm.faces)
    world = FLIP @ armature.matrix_world
    sides = 12
    for side in "LR":
        hip, knee, ankle = (world @ armature.pose.bones[f"{b}.{side}"].head for b in ("thigh", "shin", "foot"))
        # Centre line, then the leg's radius there: close at the knee, loose over the calf, gathered on the shoe.
        line = [(hip.lerp(knee, t), r) for t, r in ((0.06, 0.100), (0.25, 0.104), (0.6, 0.090), (0.92, 0.074))]
        line += [(knee.lerp(ankle, t), r) for t, r in ((0.08, 0.073), (0.35, 0.074), (0.7, 0.068), (1.02, 0.072))]
        across = Vector((1.0, 0.0, 0.0))
        rings = []
        for k, (centre, radius) in enumerate(line):
            along = (line[min(k + 1, len(line) - 1)][0] - line[max(k - 1, 0)][0]).normalized()
            u = (across - along * across.dot(along)).normalized()
            w = along.cross(u)
            rings.append([bm.verts.new(centre + (u * math.cos(a) + w * math.sin(a)) * radius)
                          for a in (2 * math.pi * n / sides for n in range(sides))])
        made = [bm.faces.new((a[n], a[(n + 1) % sides], b[(n + 1) % sides], b[n]))
                for a, b in zip(rings, rings[1:]) for n in range(sides)]
        bmesh.ops.recalc_face_normals(bm, faces=made)
        flat_cloth(bm, made)
    bm.normal_update()
    return bm


def lay_over(shirt, legs):
    """Lays a seated shirt on the thighs it hangs across; where the two crossed, scraps of each showed through."""
    tree = BVHTree.FromBMesh(legs)
    for v in shirt.verts:
        place, normal, _, distance = tree.find_nearest(v.co, 0.05)
        # The hem that runs down behind the thigh stays between it and the seat.
        if place is not None and normal.z > -0.3 and (v.co - place).dot(normal) < 0.010:
            v.co = place + normal * 0.012
    shirt.normal_update()


def is_lock(face, uv):
    """Whether a hair face is one of the combed locks, which use the right part of their cut's quarter tile."""
    return (sum(loop[uv].uv.x for loop in face.loops) / len(face.loops) * 8) % 1.0 > 0.625


def shave(hair, atlas):
    """Drops the hem of a haircut or beard that the atlas paints clear. Players' hair is cut out there; the crowd's is
    solid, and the hem stood out from the neck and jaw as flaps of skin."""
    uv = hair.loops.layers.uv.active
    size = atlas.shape[0]

    def grown(loop):
        u, v = loop[uv].uv
        return atlas[min(size - 1, max(0, int(v * size))), min(size - 1, max(0, int(u * size)))]

    bare = [f for f in hair.faces if max(grown(loop) for loop in f.loops) < 0.12]
    bmesh.ops.delete(hair, geom=bare, context="FACES")
    drop(hair, lambda v: not v.link_faces)


def hair_cover(path):
    """The atlas's alpha, bottom row first as texture coordinates count."""
    image = bpy.data.images.load(str(path))
    pixels = np.empty(len(image.pixels), dtype=np.float32)
    image.pixels.foreach_get(pixels)
    return pixels.reshape(image.size[1], image.size[0], 4)[..., 3]


def build(glb_path, person):
    """One spectator at three levels of detail, in glTF space facing -Z."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(glb_path))
    objects = {o.name: o for o in bpy.data.objects}
    armature = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    armature.animation_data_clear()
    pose(armature, person)
    cover = hair_cover(glb_path.with_name("player-albedo.png"))
    female = person.get("female", False)
    parts = []

    sleeves = person.get("sleeves", False)
    arms = (b"clavicle", b"upper_arm", b"forearm", b"elbow", b"axilla", b"hand", b"index", b"little", b"middle", b"ring", b"thumb")
    legs = (b"thigh", b"shin", b"knee", b"foot", b"toe", b"hip", b"pelvis", b"spine")
    wrists = [FLIP @ armature.matrix_world @ armature.pose.bones[f"hand.{side}"].head for side in "LR"]
    head, rest_z, owner, tucked = posed(objects["FE Skin"])
    # The collarbones stay with the head down to where any collar covers them; without them the neck had two holes.
    drop(head, lambda v: v[owner].startswith(arms[1:] + legs) or (v[tucked] > 0.5 and v[rest_z] < 1.40))
    parts.append(("head", SKIN, head))
    parts.append((TROUSERS, TROUSERS, trousers(armature, objects["FE Shorts"], objects["FE Skin"], person.get("standing", False))))
    hands, _, owner, tucked = posed(objects["FE Skin"])
    # Only what lies deep in the sleeve goes: folding the arms draws the cuff up and bares the rest.
    drop(hands, lambda v: not v[owner].startswith(arms[1:]) or v[tucked] > 0.98 or (
        # A long sleeve leaves the hand and the end of the wrist that goes into the cuff.
        sleeves and not v[owner].startswith(arms[5:]) and min((v.co - w).length for w in wrists) > 0.055))
    parts.append(("arms", SKIN, hands))

    shirt, rest_z, owner, _ = posed(objects["FE Jersey"])
    unline(shirt, objects["FE Jersey"], objects["FE Skin"])
    relax(shirt, 4)
    for v in shirt.verts:
        waist = smooth(1.42, 1.12, v[rest_z])
        front = smooth(-0.02, 0.10, v.co.y)
        v.co += v.normal * (0.007 + 0.012 * waist)
        v.co.y += person["belly"] * waist * front
        if person.get("standing"):
            # A match shirt hangs past the hips; a spectator's ends at them.
            v.co.z += 0.25 * max(0.0, 1.08 - v[rest_z])
    if not person.get("standing"):
        lay_over(shirt, parts[1][2])
    relax(shirt, 1)
    parts.append((SHIRT, SHIRT, shirt))
    if sleeves:
        arm, *_ = posed(objects["FE Sleeve long"])
        relax(arm, 2)
        for v in arm.verts:
            v.co += v.normal * 0.012
        # The painted cuff of a match sleeve breaks into scraps on two hundred triangles.
        flat_cloth(arm, arm.faces)
        parts.append(("sleeve", SHIRT, arm))

    hair, rest_z, _, _ = posed(objects[f"FE Hair {person['hair']}"])
    uv = hair.loops.layers.uv.active
    if person["hair"] != "buzz":
        # A clipped cut has no locks, and its undercoat fills the whole quarter tile.
        bmesh.ops.delete(hair, geom=[f for f in hair.faces if is_lock(f, uv)], context="FACES")
    drop(hair, lambda v: not v.link_faces)
    shave(hair, cover)
    for v in hair.verts:
        # Without its locks a cut is only the undercoat, so it gets their thickness back.
        v.co += v.normal * (0.012 * smooth(1.70, 1.77, v[rest_z]) if person["hair"] != "buzz" else 0.003)
    if person["hair"] == "medium":
        low = min(v[rest_z] for v in hair.verts)
        for v in hair.verts:
            # Long hair: the back and sides of the cut drawn down to the shoulders.
            fall = smooth(low + 0.10, low, v[rest_z])
            v.co.z -= 0.15 * fall
            v.co += Vector((v.normal.x, min(0.0, v.normal.y), 0.0)) * 0.018 * smooth(1.76, 1.68, v[rest_z])
    hair.normal_update()
    parts.append((HAIR, HAIR, hair))
    if "beard" in person:
        beard, *_ = posed(objects[f"FE Beard {person['beard']}"])
        buv = beard.loops.layers.uv.active
        # Spectators render beards solid without cutout, so drop the beard hair cards just like hair locks.
        bmesh.ops.delete(beard, geom=[f for f in beard.faces if (sum(l[buv].uv.x for l in f.loops) / len(f.loops) * 4) % 1.0 > 0.625],
                         context="FACES")
        drop(beard, lambda v: not v.link_faces)
        shave(beard, cover)
        parts.append(("beard", HAIR, beard))

    # A football boot reduced to a hundred triangles falls to pieces; its hull is a plain shoe.
    boots, *_ = posed(objects["FE Boots"])
    shoes = bmesh.new()
    shoes.loops.layers.uv.new("UVMap")
    for side in (-1, 1):
        points = [shoes.verts.new(v.co) for v in boots.verts if v.co.x * side > 0]
        made = bmesh.ops.convex_hull(shoes, input=points)
        inside = [g for g in made["geom_interior"] + made["geom_unused"] if isinstance(g, bmesh.types.BMVert)]
        bmesh.ops.delete(shoes, geom=list(set(inside)), context="VERTS")
    boots.free()
    flat_cloth(shoes, shoes.faces)
    shoes.normal_update()
    parts.append((SHOES, SHOES, shoes))
    eyes, *_ = posed(objects["FE Eyes"])
    parts.append((EYES, EYES, eyes))

    everyone = [v for _, _, bm in parts for v in bm.verts]
    floor = min(v.co.z for v in everyone)
    seat = parts[1][2]
    neck = (FLIP @ armature.matrix_world @ armature.pose.bones["neck"].head).z
    scale = 0.93 if female else 0.98
    if person.get("standing"):
        ahead = STAND_FORWARD
        up = -floor * scale
    else:
        # The seat of the trousers rests on the pan; the feet follow from there, as they do on a real seat.
        up = max(-floor * scale, SEAT_HEIGHT - min(v.co.z for v in seat.verts if v.co.y < 0.12) * scale)
        ahead = 0.02
    for v in everyone:
        # An athlete's shoulders on an ordinary frame, under a head that keeps its size.
        above = v.co.z - neck
        body = smooth(0.06, -0.10, above)
        wide = 1.0 - (1.0 - person["width"] * (0.86 if female else 0.90)) * body * smooth(-0.62, -0.25, above)
        v.co = Vector((v.co.x * scale * wide, v.co.y * scale + ahead, v.co.z * scale + up))

    # The seat decides how high the hips are; the shins reach down from there to the step.
    low, knee = min(v.co.z for v in everyone), SEAT_HEIGHT - 0.04
    for v in everyone:
        if v.co.z < knee:
            v.co.z -= low * (knee - v.co.z) / (knee - low)

    levels = []
    for budget in BUDGET:
        vertices, triangles = [], []
        for key, material, source in parts:
            if key in budget and len(source.faces):
                emit(source, material, budget[key], vertices, triangles)
        levels.append((vertices, triangles))
    for _, _, bm in parts:
        bm.free()
    return levels


class Atlas:
    """Texture coordinates looked up on the full surface, one island of the atlas at a time.

    Reducing a mesh drags its seams: a triangle left with corners in two islands smears everything between them. Each
    reduced triangle takes the island under its middle instead, and every corner the nearest place on that island."""

    def __init__(self, bm):
        uv = bm.loops.layers.uv.active
        owner = {}
        parent = list(range(len(bm.faces)))

        def find(i):
            while parent[i] != i:
                parent[i] = parent[parent[i]]
                i = parent[i]
            return i

        bm.faces.index_update()
        bm.verts.index_update()
        for face in bm.faces:
            for loop in face.loops:
                key = (loop.vert.index, round(loop[uv].uv.x * 8192), round(loop[uv].uv.y * 8192))
                other = owner.setdefault(key, face.index)
                parent[find(face.index)] = find(other)
        self.island = [find(i) for i in range(len(bm.faces))]
        points = [v.co.copy() for v in bm.verts]
        self.corners = [[(points[l.vert.index], l[uv].uv.copy()) for l in f.loops] for f in bm.faces]
        self.whole = BVHTree.FromPolygons(points, [[l.vert.index for l in f.loops] for f in bm.faces])
        self.points = points
        self.polygons = [[l.vert.index for l in f.loops] for f in bm.faces]
        self.built = {}

    def tree(self, root):
        if root not in self.built:
            members = [i for i, r in enumerate(self.island) if r == root]
            self.built[root] = members, BVHTree.FromPolygons(self.points, [self.polygons[i] for i in members])
        return self.built[root]

    def triangle(self, corners):
        middle = sum(corners, Vector()) / 3
        members, tree = self.tree(self.island[self.whole.find_nearest(middle)[2]])
        found = []
        for corner in corners:
            place, _, local, _ = tree.find_nearest(corner)
            polygon = self.corners[members[local]]
            weights = poly_3d_calc([p for p, _ in polygon], place)
            found.append((sum(w * uv.x for w, (_, uv) in zip(weights, polygon)),
                          sum(w * uv.y for w, (_, uv) in zip(weights, polygon))))
        return found


def emit(source, material, budget, vertices, triangles):
    mesh = bpy.data.meshes.new("part")
    source.to_mesh(mesh)
    obj = bpy.data.objects.new("part", mesh)
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    mesh.calc_loop_triangles()
    count = len(mesh.loop_triangles)
    if count > budget:
        reduce = obj.modifiers.new("reduce", "DECIMATE")
        reduce.ratio = budget / count
        reduce.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier="reduce")
    for polygon in obj.data.polygons:
        polygon.use_smooth = True
    obj.data.calc_loop_triangles()
    atlas = Atlas(source)
    seen = {}
    for triangle in obj.data.loop_triangles:
        indices = list(triangle.vertices)
        for index, (u, v) in zip(indices, atlas.triangle([obj.data.vertices[i].co for i in indices])):
            v = 1.0 - v
            key = (index, round(u * 2048), round(v * 2048))
            if key not in seen:
                seen[key] = len(vertices)
                vertex = obj.data.vertices[index]
                p, n = vertex.co, vertex.normal
                vertices.append((p.x, p.z, -p.y, n.x, n.z, -n.y, u, v, material))
            triangles.append(seen[key])
    bpy.data.objects.remove(obj, do_unlink=True)


def chunk_file_bytes(magic: bytes, content_version: int, chunks):
    """Writes the ChunkFile container read by ChunkFile.read in Fenix.Engine.Core/Assets.fs."""
    assert len(magic) == 8
    header_bytes, entry_bytes, hash_bytes = 24, 24, 32

    def align16(value):
        return (value + 15) & ~15

    offsets = []
    offset = align16(header_bytes + len(chunks) * entry_bytes)
    for _, payload in chunks:
        offsets.append(offset)
        offset = align16(offset + len(payload))
    payload_end = offset

    buf = bytearray(payload_end)
    buf[0:8] = magic
    struct.pack_into("<III", buf, 8, CONTAINER_VERSION, content_version, len(chunks))
    for index, (chunk_id, payload) in enumerate(chunks):
        assert len(chunk_id) == 4
        at = header_bytes + index * entry_bytes
        buf[at:at + 4] = chunk_id
        struct.pack_into("<QQ", buf, at + 8, offsets[index], len(payload))
        buf[offsets[index]:offsets[index] + len(payload)] = payload

    body = bytes(buf)
    return body + hashlib.sha256(body).digest()


def pack_crowd(variants, out_path: pathlib.Path):
    all_verts = []
    all_indices = []
    meta = []

    for lods in variants:
        entry = []
        for lv, li in lods:
            vbase = len(all_verts)
            all_verts.extend(lv)
            ifirst = len(all_indices)
            all_indices.extend(i + vbase for i in li)
            entry.extend((ifirst, len(li)))
        meta.append(tuple(entry))

    variants_payload = b"".join(struct.pack("<IIIIII", *entry) for entry in meta)
    vertices_payload = b"".join(
        struct.pack("<ffffffffI", px, py, pz, nx, ny, nz, u, v, mat_id)
        for px, py, pz, nx, ny, nz, u, v, mat_id in all_verts
    )
    indices_payload = struct.pack(f"<{len(all_indices)}I", *all_indices)

    data = chunk_file_bytes(
        MAGIC,
        CONTENT_VERSION,
        [(b"VARS", variants_payload), (b"VERT", vertices_payload), (b"INDX", indices_payload)],
    )

    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_bytes(data)
    print(f"AUTHORED CROWD FECRWD02 ({len(variants)} people): {len(all_verts)} verts, {len(all_indices)//3} tris, {len(data)} bytes -> {out_path}")
    for vi, (f0, c0, f1, c1, f2, c2) in enumerate(meta):
        print(f"  variant {vi}: LOD0={c0//3} tris, LOD1={c1//3} tris, LOD2={c2//3} tris")


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    pack_crowd([build(pathlib.Path(argv[0]), person) for person in PEOPLE], pathlib.Path(argv[1]))


if __name__ == "__main__":
    main()
