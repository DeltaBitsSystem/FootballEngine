"""Character source for the asset bench: the runtime player pack (skinned GLB + atlas) posed from the motion database.

Imported by render_views.py inside Blender. The player is shaded from the same atlas the runtime samples (albedo,
tangent-space normal in RGB and roughness in A of the normal-roughness map), with the shader's textile roughness
floor, so the bench judges the pixels the game will draw rather than a nicer Blender material.
"""

import json
import math
import os
import pathlib
import struct
import sys

import bpy
import numpy as np
from mathutils import Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Tools", "MatchViewer3D", "Mocap"))
from build_motion_db import Rig, euler_xyz, quat_to_matrix  # noqa: E402

# AthleteSurface.wgsl floors textile roughness; the bench must not show a glossier kit than the game draws.
TEXTILE_ROUGHNESS_FLOOR = 0.74
ATLAS_COLUMNS = 4


def read_database(path):
    """Clips of motion-db.bin as {name: [(head, quats)]}; mirrors MotionDatabase.fs's reader."""
    data = pathlib.Path(path).read_bytes()
    if data[:8] != b"FEMODB01":
        raise SystemExit(f"{path} is not a motion database")
    offset = 8
    _, _, joints = struct.unpack_from("<IHH", data, offset)
    offset += 8

    def string():
        nonlocal offset
        (length,) = struct.unpack_from("<H", data, offset)
        offset += 2
        text = data[offset:offset + length].decode("utf-8")
        offset += length
        return text

    names = [string() for _ in range(joints)]
    (count,) = struct.unpack_from("<I", data, offset)
    offset += 4
    clips = {}
    for _ in range(count):
        name, _source, _family = string(), string(), string()
        (frames,) = struct.unpack_from("<I", data, offset)
        offset += 4
        records = []
        for _ in range(frames):
            head = struct.unpack_from("<6fB", data, offset)
            offset += 25
            quats = np.array(struct.unpack_from(f"<{joints * 4}h", data, offset), float).reshape(joints, 4) / 32767.0
            offset += joints * 8
            records.append((head, quats / np.linalg.norm(quats, axis=1, keepdims=True)))
        clips[name] = records
    return names, clips


def atlas_material(name, albedo_path, detail_path, row_offset):
    """Runtime-equivalent athlete shading: one atlas, tile identity from UV, textile roughness floor."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    uv = nt.nodes.new("ShaderNodeUVMap")
    # Away kits read the lower half of the atlas; the runtime shifts V by 0.5 exactly like this.
    shift = nt.nodes.new("ShaderNodeVectorMath")
    shift.operation = "ADD"
    shift.inputs[1].default_value = (0.0, -row_offset, 0.0)
    nt.links.new(uv.outputs["UV"], shift.inputs[0])

    def image(path, colour):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = bpy.data.images.load(path, check_existing=True)
        n.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        n.image.alpha_mode = "CHANNEL_PACKED"
        n.interpolation = "Cubic" if colour else "Linear"
        nt.links.new(shift.outputs[0], n.inputs["Vector"])
        return n

    albedo, detail = image(albedo_path, True), image(detail_path, False)
    nt.links.new(albedo.outputs["Color"], bsdf.inputs["Base Color"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nm.uv_map = "UVMap"
    # The atlas stores +Y along glTF V (rows downward); Blender's normal map reads +Y along its V (upward).
    split = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(detail.outputs["Color"], split.inputs["Color"])
    flip = nt.nodes.new("ShaderNodeMath"); flip.operation = "SUBTRACT"; flip.inputs[0].default_value = 1.0
    nt.links.new(split.outputs["Green"], flip.inputs[1])
    join = nt.nodes.new("ShaderNodeCombineColor")
    nt.links.new(split.outputs["Red"], join.inputs["Red"]); nt.links.new(flip.outputs[0], join.inputs["Green"])
    nt.links.new(split.outputs["Blue"], join.inputs["Blue"])
    nt.links.new(join.outputs["Color"], nm.inputs["Color"])
    # Albedo alpha is hair coverage; the runtime turns it into MSAA samples, dithered rendering is the bench's match.
    nt.links.new(albedo.outputs["Alpha"], bsdf.inputs["Alpha"])
    m.surface_render_method = "DITHERED"
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    # Textile tiles (jersey, shorts, socks: columns 0-2 of row 0) get the runtime's roughness floor.
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(uv.outputs["UV"], sep.inputs[0])
    col = nt.nodes.new("ShaderNodeMath"); col.operation = "MULTIPLY"; col.inputs[1].default_value = ATLAS_COLUMNS
    nt.links.new(sep.outputs["X"], col.inputs[0])
    is_textile_col = nt.nodes.new("ShaderNodeMath"); is_textile_col.operation = "LESS_THAN"
    is_textile_col.inputs[1].default_value = 3.0
    nt.links.new(col.outputs[0], is_textile_col.inputs[0])
    # glTF row 0 sits at Blender V in [0.75, 1].
    is_row0 = nt.nodes.new("ShaderNodeMath"); is_row0.operation = "GREATER_THAN"; is_row0.inputs[1].default_value = 0.75
    nt.links.new(sep.outputs["Y"], is_row0.inputs[0])
    textile = nt.nodes.new("ShaderNodeMath"); textile.operation = "MULTIPLY"
    nt.links.new(is_textile_col.outputs[0], textile.inputs[0]); nt.links.new(is_row0.outputs[0], textile.inputs[1])
    floor = nt.nodes.new("ShaderNodeMath"); floor.operation = "MULTIPLY"; floor.inputs[1].default_value = TEXTILE_ROUGHNESS_FLOOR
    nt.links.new(textile.outputs[0], floor.inputs[0])
    rough = nt.nodes.new("ShaderNodeMath"); rough.operation = "MAXIMUM"
    nt.links.new(detail.outputs["Alpha"], rough.inputs[0]); nt.links.new(floor.outputs[0], rough.inputs[1])
    clampr = nt.nodes.new("ShaderNodeClamp"); clampr.inputs["Min"].default_value = 0.18
    nt.links.new(rough.outputs[0], clampr.inputs["Value"])
    nt.links.new(clampr.outputs[0], bsdf.inputs["Roughness"])
    # Skin subsurface stays off: the runtime has only a small wrap term, and the bench must not flatter skin.
    return m


class CharacterSource:
    """Imports the player pack once per LOD file and bakes posed copies as plain meshes for the bench."""

    def __init__(self, spec):
        self.spec = spec
        assets = os.path.join(ROOT, spec.get("assets", "FootballEngine.Client/Assets/MatchViewer"))
        self.assets = assets
        self.glbs = [os.path.join(assets, p) for p in spec.get("lodFiles", [spec.get("glb", "player.glb")])]
        row = 0.5 if spec.get("kit", "home") == "away" else 0.0
        self.material = atlas_material("bench.athlete", os.path.join(assets, spec.get("albedo", "player-albedo.png")),
                                       os.path.join(assets, spec.get("detail", "player-normal-roughness.png")), row)
        self.rig = Rig(self.glbs[0])
        # Staged packs live in a sub-folder; the motion database is always the live one unless the brief says otherwise.
        names, self.clips = read_database(os.path.join(ROOT, spec.get("motionDb", "FootballEngine.Client/Assets/MatchViewer/motion-db.bin")))
        self.driven = {self.rig.index[n]: i for i, n in enumerate(names)}
        self.rest = []
        for j in range(len(self.rig.names)):
            m = np.eye(4)
            m[:3, :3] = self.rig.rest_rotation[j]
            m[:3, 3] = self.rig.rest_position[j]
            self.rest.append(m)
        self.packs = [self._import(path, i) for i, path in enumerate(self.glbs)]

    def _import(self, path, index):
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=path)
        new = [o for o in bpy.data.objects if o not in before]
        arm = next(o for o in new if o.type == "ARMATURE")
        for o in new:
            o.animation_data_clear()
        hair_choice = self.spec.get("hair")
        meshes = []
        for o in new:
            # The importer also creates an icosphere as the bones' display shape; it is not part of the athlete.
            if o.type != "MESH" or o.parent is not arm:
                if o.type == "MESH":
                    bpy.data.objects.remove(o, do_unlink=True)
                continue
            o.data.materials.clear()
            o.data.materials.append(self.material)
            meshes.append(o)
        if hair_choice and hair_choice != "pack":
            hb = set(bpy.data.objects)
            bpy.ops.import_scene.gltf(filepath=os.path.join(self.assets, "player-hair.glb"))
            hnew = [o for o in bpy.data.objects if o not in hb]
            for o in hnew:
                o.animation_data_clear()
            for o in hnew:
                if o.type == "MESH" and o.name.endswith(hair_choice):
                    o.data.materials.clear()
                    o.data.materials.append(self.material)
                    mod = next((m for m in o.modifiers if m.type == "ARMATURE"), None) or o.modifiers.new("skin", "ARMATURE")
                    mod.object = arm
                    o.parent = arm
                    meshes.append(o)
            for o in hnew:
                if o not in meshes:
                    bpy.data.objects.remove(o, do_unlink=True)
            for o in list(meshes):
                if o.name.startswith("FE Hair") and not o.name.endswith(hair_choice):
                    meshes.remove(o)
                    bpy.data.objects.remove(o, do_unlink=True)
        for o in meshes:
            o.hide_render = True
        return arm, meshes

    def records(self, clip):
        return self.clips[clip]

    def _worlds(self, record):
        (gx, gz, yaw, px, py, pz, _), quats = record
        rig = self.rig
        yaw_r = euler_xyz(0.0, yaw, 0.0)
        ground = np.array([gx, 0.0, gz])
        worlds = [None] * len(rig.names)
        for j in rig.order:
            parent = rig.parent[j]
            m = np.eye(4)
            if parent < 0:
                m[:3, :3] = yaw_r
                m[:3, 3] = ground
            elif rig.names[j] == "pelvis":
                m[:3, :3] = yaw_r @ quat_to_matrix(quats[self.driven[j]])
                m[:3, 3] = ground + yaw_r @ np.array([px, py, pz])
            else:
                local = np.eye(4)
                local[:3, :3] = quat_to_matrix(quats[self.driven[j]]) if j in self.driven else rig.bind_rotation[j]
                local[:3, 3] = rig.bind_translation[j]
                m = worlds[parent] @ local
            worlds[j] = m
        return worlds

    def pose(self, arm, record):
        """Pose `arm` from a database record, re-centred on the ground point and facing its stored yaw removed."""
        for pb in arm.pose.bones:
            pb.matrix_basis = Matrix.Identity(4)
        if record is None:
            return
        (gx, gz, yaw, *rest), quats = record
        # The bench places the athlete itself; drop the clip's ground travel and heading.
        record = ((0.0, 0.0, 0.0, *rest), quats)
        worlds = self._worlds(record)
        c = Matrix.Rotation(math.radians(90.0), 4, "X")
        desired = {}
        for j, name in enumerate(self.rig.names):
            delta = Matrix((worlds[j] @ np.linalg.inv(self.rest[j])).tolist())
            desired[name] = c @ delta @ c.inverted() @ arm.data.bones[name].matrix_local
        for pb in arm.pose.bones:
            rb = pb.bone
            if pb.name not in desired:
                continue
            if rb.parent is None:
                relative, parent_pose = rb.matrix_local, Matrix.Identity(4)
            else:
                relative = rb.parent.matrix_local.inverted() @ rb.matrix_local
                parent_pose = desired.get(rb.parent.name, rb.parent.matrix_local)
            pb.matrix_basis = relative.inverted() @ parent_pose.inverted() @ desired[pb.name]

    def bake(self, lod, record, name, placement):
        """A static, joined copy of LOD `lod` in the given pose, placed like the game would place it."""
        arm, meshes = self.packs[min(lod, len(self.packs) - 1)]
        self.pose(arm, record)
        bpy.context.view_layer.update()
        dg = bpy.context.evaluated_depsgraph_get()
        parts = []
        for o in meshes:
            ev = o.evaluated_get(dg)
            me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
            me.transform(o.matrix_world)
            part = bpy.data.objects.new(f"{name}.{o.name}", me)
            bpy.context.scene.collection.objects.link(part)
            parts.append(part)
        bpy.ops.object.select_all(action="DESELECT")
        for p in parts:
            p.select_set(True)
        bpy.context.view_layer.objects.active = parts[0]
        bpy.ops.object.join()
        obj = bpy.context.view_layer.objects.active
        obj.name = name
        obj["fe_parts"] = json.dumps(sorted(o.name for o in meshes))
        if placement is not None:
            obj.matrix_world = placement
        return obj


def first_record(source, pose):
    if not pose:
        return None
    records = source.records(pose["clip"])
    return records[min(pose.get("frame", 0), len(records) - 1)]
