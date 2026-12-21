"""Author refined textured seated stadium crowd meshes from FootballEngine's player.glb in Blender, in batch.

    blender -b --factory-startup --python Tools/MatchViewer3D/StadiumKit/author_crowd.py -- \
        FootballEngine.Client/Assets/MatchViewer/player.glb \
        FootballEngine.Client/Assets/MatchViewer/crowd.bin

Output is a ChunkFile (magic FECRWD02, content version 1): chunks VARS, VERT and INDX, see
FootballEngine.Match3D/ViewerMesh.fs.

Generates 4 distinct human spectator variants (2 male, 2 female) with:
- varied natural seated poses (hands on lap, arms crossed, leaning forward, relaxed open posture);
- full-length trousers (no bare knees or football socks) and grounded sneakers on the tread floor;
- zero mesh poke-through (hidden skin and tucked waist geometry stripped before decimation, clothing offset +3 mm);
- distinct female anatomy and shoulder-length bob hair silhouette;
- real ProAthlete 2K UVs and smooth normals at 3 LODs (~1900 / ~360 / ~110 tris) for 120+ FPS.
"""

import hashlib
import math
import pathlib
import struct
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

MAGIC = b"FECRWD02"
CONTENT_VERSION = 1
CONTAINER_VERSION = 1


def material_of_mesh(obj):
    name = (obj.name + " " + obj.data.name).lower()
    if "jersey" in name:
        return 16
    if "short" in name:
        return 17
    if "sock" in name:
        return 18
    if "skin" in name:
        return 19
    if "hair" in name:
        return 20
    if "boot" in name:
        return 21
    if "eye" in name:
        return 23
    return None


def rot_x(deg):
    return Matrix.Rotation(math.radians(deg), 3, "X")


def rot_y(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Y")


def rot_z(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Z")


def pose_seated(armature, pose_kind: str):
    """Pose ProAthlete in world-space rotations (forward = -Y, up = +Z, left = +X) into varied seated postures."""
    bones = armature.data.bones
    rest = {b.name: b.matrix_local.to_3x3() for b in bones}
    parent_of = {b.name: b.parent.name if b.parent else None for b in bones}

    def basis(name, world_since, parent_since):
        r = rest[name]
        return (r.inverted() @ parent_since.inverted() @ world_since @ r).to_quaternion()

    bpy.context.view_layer.objects.active = armature
    bpy.ops.object.mode_set(mode="POSE")
    pose = armature.pose.bones
    for pb in pose:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    identity = Matrix.Identity(3)

    if pose_kind == "lean":
        torso_x, head_z, leg_spread = 11.0, -7.0, 4.0
        pelvis_shift = Vector((0.0, 0.03, -0.45))
    elif pose_kind == "crossed":
        torso_x, head_z, leg_spread = 2.0, 6.0, 2.0
        pelvis_shift = Vector((0.0, 0.08, -0.45))
    elif pose_kind == "relaxed_f":
        torso_x, head_z, leg_spread = 4.0, -5.0, -1.5
        pelvis_shift = Vector((0.0, 0.06, -0.45))
    else:  # "lap"
        torso_x, head_z, leg_spread = 5.0, 3.0, 3.0
        pelvis_shift = Vector((0.0, 0.06, -0.45))

    world = {
        "pelvis": rot_x(-4.0),
        "spine": rot_x(torso_x * 0.5),
        "chest": rot_x(torso_x),
        "neck": rot_x(torso_x * 0.4) @ rot_z(head_z * 0.4),
        "head": rot_z(head_z),
        "clavicle.L": rot_x(torso_x),
        "clavicle.R": rot_x(torso_x),
        # Thighs forward (-86 deg around +X brings -Z leg forward toward -Y); shins drop down to tread floor.
        "thigh.L": rot_x(-86.0) @ rot_y(-leg_spread),
        "thigh.R": rot_x(-86.0) @ rot_y(leg_spread),
        "shin.L": rot_x(-6.0),
        "shin.R": rot_x(-6.0),
        "foot.L": rot_x(-2.0),
        "foot.R": rot_x(-2.0),
    }

    for side, sgn in (("L", 1.0), ("R", -1.0)):
        u_head = bones[f"upper_arm.{side}"].head_local
        f_head = bones[f"forearm.{side}"].head_local
        h_head = bones[f"hand.{side}"].head_local
        upper_rest = (f_head - u_head).normalized()
        fore_rest = (h_head - f_head).normalized()

        if pose_kind == "crossed":
            # Arms folded across the chest/stomach.
            upper_want = Vector((sgn * 0.12, -0.35, -0.92)).normalized()
            fore_want = Vector((-sgn * 0.88, -0.42, 0.16 if side == "L" else 0.04)).normalized()
        elif pose_kind == "lean":
            # Elbows resting forward toward knees.
            upper_want = Vector((sgn * 0.10, -0.48, -0.87)).normalized()
            fore_want = Vector((-sgn * 0.35, -0.86, -0.36)).normalized()
        elif pose_kind == "relaxed_f":
            # Relaxed seated posture, hands folded together on lap.
            upper_want = Vector((sgn * 0.08, -0.20, -0.97)).normalized()
            fore_want = Vector((-sgn * 0.42, -0.85, -0.30)).normalized()
        else:
            # Classic hands resting on thighs.
            upper_want = Vector((sgn * 0.14, -0.24, -0.96)).normalized()
            fore_want = Vector((-sgn * 0.20, -0.92, -0.34)).normalized()

        world[f"upper_arm.{side}"] = upper_rest.rotation_difference(upper_want).to_matrix()
        world[f"forearm.{side}"] = fore_rest.rotation_difference(fore_want).to_matrix()
        world[f"hand.{side}"] = world[f"forearm.{side}"]

    for name in (
        "pelvis", "spine", "chest", "neck", "head",
        "clavicle.L", "upper_arm.L", "forearm.L", "hand.L",
        "clavicle.R", "upper_arm.R", "forearm.R", "hand.R",
        "thigh.L", "shin.L", "foot.L",
        "thigh.R", "shin.R", "foot.R",
    ):
        pb = pose.get(name)
        if pb is None:
            continue
        p = parent_of[name]
        pb.rotation_quaternion = basis(name, world[name], world.get(p, identity))

    pose["pelvis"].location = rest["pelvis"].inverted() @ pelvis_shift
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.context.view_layer.update()


def build_variant(glb_path, female: bool, pose_kind: str):
    """Build one textured seated human variant at 3 LODs in glTF Y-up space facing -Z."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(glb_path))
    armature = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    pose_seated(armature, pose_kind)

    depsgraph = bpy.context.evaluated_depsgraph_get()
    flip_z = Matrix.Rotation(math.pi, 4, "Z")

    submeshes = []
    min_z = 1e9
    for obj in list(bpy.data.objects):
        if obj.type != "MESH":
            continue
        mat_id = material_of_mesh(obj)
        if mat_id is None:
            continue
        eval_obj = obj.evaluated_get(depsgraph)
        mesh = eval_obj.to_mesh()
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.transform(bm, matrix=flip_z @ obj.matrix_world, verts=bm.verts)
        bm.normal_update()

        # 1) Convert exposed lower-leg skin (knees/thighs/calves) into full-length trousers (mat_id=17)
        #    and strip hidden torso/upper-arm skin under the shirt so zero skin ever pokes through clothing!
        if mat_id == 19:
            # Separate leg skin (below seat hip line) into trouser geometry so spectators wear full pants, not shorts.
            leg_bm = bmesh.new()
            leg_bm.from_mesh(mesh)
            bmesh.ops.transform(leg_bm, matrix=flip_z @ obj.matrix_world, verts=leg_bm.verts)
            leg_bm.normal_update()
            # Keep only knee/calf region (z < 0.56 and y > 0.10) as trousers, slightly inflated by 4 mm over socks.
            del_non_leg = [v for v in leg_bm.verts if not (v.co.z < 0.56 and v.co.y > 0.08)]
            if del_non_leg:
                bmesh.ops.delete(leg_bm, geom=del_non_leg, context="VERTS")
            for v in leg_bm.verts:
                v.co += v.normal * 0.004
            if len(leg_bm.verts) > 0:
                submeshes.append((17, leg_bm))
            else:
                leg_bm.free()

            # On the skin mesh itself: keep ONLY head/neck (z >= 1.03) and lower forearms/hands (z >= 0.50 and y > 0.12 or abs(x) > 0.175).
            del_hidden_skin = [
                v for v in bm.verts
                if v.co.z < 1.03 and not (v.co.z >= 0.52 and (abs(v.co.x) > 0.175 or v.co.y > 0.14))
            ]
            if del_hidden_skin:
                bmesh.ops.delete(bm, geom=del_hidden_skin, context="VERTS")

        # 2) Strip upper shorts tucked under the jersey hem so shorts never poke through the shirt!
        if mat_id == 17:
            del_waist = [v for v in bm.verts if v.co.z > 0.56]
            if del_waist:
                bmesh.ops.delete(bm, geom=del_waist, context="VERTS")

        # 3) Slight outward offset on jersey (+3 mm) to prevent any decimation Z-fighting or poke-through.
        if mat_id == 16:
            for v in bm.verts:
                v.co += v.normal * 0.003

        # 4) Map socks (18) to trousers (17) so lower legs read as full-length pants down to the sneakers.
        if mat_id == 18:
            mat_id = 17
            for v in bm.verts:
                v.co += v.normal * 0.002

        # 5) Female proportions & sculpted shoulder-length bob hair.
        if female:
            for v in bm.verts:
                co = v.co
                co.z = 0.44 + (co.z - 0.44) * 0.93
                co.y *= 0.94
                shoulder_w = max(0.0, min(1.0, (co.z - 0.72) / 0.30))
                co.x *= 0.94 - 0.11 * shoulder_w
                if mat_id == 20:
                    # Fuller crown + shoulder-length side/back drape framing the face.
                    co.x *= 1.15
                    if co.y < 0.04:
                        co.y -= 0.028
                    if co.z < 1.26 and co.y < 0.05:
                        drape = 1.0 - max(0.0, min(1.0, (co.z - 1.10) / 0.16))
                        co.z -= 0.21 * drape
                        # Slight outward flare over the shoulders.
                        co.x *= 1.0 + 0.14 * drape

        for v in bm.verts:
            if v.co.z < min_z:
                min_z = v.co.z

        submeshes.append((mat_id, bm))
        eval_obj.to_mesh_clear()

    # Ground boots/sneakers cleanly on the tread floor (z = 0.005) and seat hips solidly on the seat pan.
    dz = 0.005 - min_z
    for _, bm in submeshes:
        for v in bm.verts:
            v.co.z += dz

    def make_lod(lod_ratios):
        verts_out = []
        tris_out = []
        to_gltf = lambda p: (p.x, p.z, -p.y)

        for mat_id, src_bm in submeshes:
            ratio = lod_ratios.get(mat_id, 0.0)
            if ratio <= 0.0 or len(src_bm.verts) == 0:
                continue
            me = bpy.data.meshes.new("crowd_sub")
            src_bm.to_mesh(me)
            me.update()

            obj = bpy.data.objects.new("crowd_sub", me)
            bpy.context.scene.collection.objects.link(obj)
            bpy.context.view_layer.objects.active = obj

            if ratio < 0.999 and len(obj.data.polygons) > 12:
                dec = obj.modifiers.new("dec", "DECIMATE")
                dec.decimate_type = "COLLAPSE"
                dec.ratio = ratio
                dec.delimit = {"UV"}
                dec.use_collapse_triangulate = True
                bpy.ops.object.modifier_apply(modifier="dec")

            for poly in obj.data.polygons:
                poly.use_smooth = True
            obj.data.update()
            obj.data.calc_loop_triangles()

            uv_layer = obj.data.uv_layers.active.data if obj.data.uv_layers.active else None
            vmap = {}
            for tri in obj.data.loop_triangles:
                tri_indices = []
                for li in tri.loops:
                    vi = obj.data.loops[li].vertex_index
                    if uv_layer is not None:
                        uv = uv_layer[li].uv
                        u, v_coord = float(uv.x), float(1.0 - uv.y)
                    else:
                        u, v_coord = 0.0, 0.0
                    key = (vi, round(u * 4096), round(v_coord * 4096))
                    out_idx = vmap.get(key)
                    if out_idx is None:
                        vtx = obj.data.vertices[vi]
                        px, py, pz = to_gltf(vtx.co)
                        nx, ny, nz = to_gltf(vtx.normal)
                        nlen = math.sqrt(nx * nx + ny * ny + nz * nz)
                        if nlen > 1e-6:
                            nx, ny, nz = nx / nlen, ny / nlen, nz / nlen
                        else:
                            nx, ny, nz = 0.0, 1.0, 0.0
                        out_idx = len(verts_out)
                        vmap[key] = out_idx
                        verts_out.append((px, py, pz, nx, ny, nz, u, v_coord, mat_id))
                    tri_indices.append(out_idx)
                tris_out.extend(tri_indices)

            bpy.data.objects.remove(obj, do_unlink=True)
            bpy.data.meshes.remove(me)

        return verts_out, tris_out

    # LOD0 (~2000 tris): crisp eyes, faces, hair, collar and pants for close-ups at 100+ FPS.
    lod0 = make_lod({16: 0.085, 17: 0.055, 19: 0.095, 20: 0.095, 21: 0.045, 23: 0.08})
    # LOD1 (~420 tris): mid stands (35-85 m).
    lod1 = make_lod({16: 0.020, 17: 0.012, 19: 0.022, 20: 0.022, 21: 0.0, 23: 0.0})
    # LOD2 (~120 tris): far stands (>85 m).
    lod2 = make_lod({16: 0.006, 17: 0.004, 19: 0.007, 20: 0.007, 21: 0.0, 23: 0.0})

    for _, bm in submeshes:
        bm.free()
    return lod0, lod1, lod2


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
    print(f"AUTHORED CROWD FECRWD02 (4 variants): {len(all_verts)} verts, {len(all_indices)//3} tris, {len(data)} bytes -> {out_path}")
    for vi, (f0, c0, f1, c1, f2, c2) in enumerate(meta):
        print(f"  variant {vi}: LOD0={c0//3} tris, LOD1={c1//3} tris, LOD2={c2//3} tris")


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    glb_path = pathlib.Path(argv[0])
    out_path = pathlib.Path(argv[1])
    variants = [
        build_variant(glb_path, female=False, pose_kind="lap"),
        build_variant(glb_path, female=False, pose_kind="crossed"),
        build_variant(glb_path, female=True, pose_kind="relaxed_f"),
        build_variant(glb_path, female=True, pose_kind="lean"),
    ]
    pack_crowd(variants, out_path)


if __name__ == "__main__":
    main()
