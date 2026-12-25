"""Contact sheet of authored clips straight from their files, before they are packed. An isolated Blender job.

    blender -b --factory-startup --python render_authored.py -- <player.glb> <out-dir> <every n frames> <clip.json.gz> ...

One row a clip from the front and one from his right, with a ball where the clip marks its touch by the hands.
"""

import gzip
import json
import math
import pathlib
import subprocess
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from build_motion_db import Rig, quat_to_matrix  # noqa: E402

args = sys.argv[sys.argv.index("--") + 1:]
glb, out, every, files = args[0], pathlib.Path(args[1]), int(args[2]), args[3:]
out.mkdir(parents=True, exist_ok=True)
rig = Rig(glb)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=glb)
scene = bpy.context.scene
armature = next(o for o in scene.objects if o.type == "ARMATURE")
for item in scene.objects:
    item.animation_data_clear()
    if item.name.startswith(("FE Hair", "FE Beard")) and "short" not in item.name:
        item.hide_render = True
C = Matrix.Rotation(math.radians(90.0), 4, "X")
rest = np.stack([np.block([[rig.rest_rotation[j], np.asarray(rig.rest_position[j])[:, None]], [np.zeros((1, 3)), np.ones((1, 1))]])
                 for j in range(len(rig.names))])


def pose(frame):
    world = np.zeros((len(rig.names), 3, 3))
    for joint in rig.order:
        name, parent = rig.names[joint], rig.parent[joint]
        if name in frame["rotations"]:
            world[joint] = quat_to_matrix(frame["rotations"][name]) @ rig.rest_rotation[joint]
        elif parent < 0:
            world[joint] = rig.rest_rotation[joint]
        else:
            world[joint] = world[parent] @ rig.bind_rotation[joint]
    places = rig.forward(world, np.array(frame["pelvis"]))
    desired = {}
    for joint, name in enumerate(rig.names):
        matrix = np.eye(4)
        matrix[:3, :3], matrix[:3, 3] = world[joint], places[joint]
        if name in armature.data.bones:
            delta = Matrix((matrix @ np.linalg.inv(rest[joint])).tolist())
            desired[name] = C @ delta @ C.inverted() @ armature.data.bones[name].matrix_local
    for bone in armature.pose.bones:
        if bone.name not in desired:
            continue
        above = bone.bone.parent
        if above is None:
            bone.matrix_basis = bone.bone.matrix_local.inverted() @ desired[bone.name]
        else:
            relative = above.matrix_local.inverted() @ bone.bone.matrix_local
            bone.matrix_basis = relative.inverted() @ desired.get(above.name, above.matrix_local).inverted() @ desired[bone.name]
    return {name: places[i] for i, name in enumerate(rig.names)}


scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_shadows = True
scene.render.resolution_x, scene.render.resolution_y = 260, 230
camera = bpy.data.objects.new("eye", bpy.data.cameras.new("eye"))
camera.data.type, camera.data.ortho_scale = "ORTHO", 2.7
scene.collection.objects.link(camera)
scene.camera = camera
bpy.ops.mesh.primitive_plane_add(size=60.0)
bpy.ops.mesh.primitive_uv_sphere_add(radius=0.11)
ball = bpy.context.object
rows = []
for file in files:
    clip = json.loads(gzip.decompress(pathlib.Path(file).read_bytes()))
    frames = clip["frames"]
    touch = None if clip["family"] != "dive" else next((i for i, f in enumerate(frames) if any(f["touches"])), None)
    ball.hide_render = touch is None
    if touch is not None:
        at = pose(frames[touch])
        middle = 0.5 * (at["middle_01.L"] + at["middle_01.R"])
        ball.location = (middle[0], -middle[2], middle[1])
    chosen = list(range((touch or 0) % every, len(frames), every))
    for view, offset, turn in (("front", Vector((0, -8, 0)), 0.0), ("right", Vector((-8, 0, 0)), -math.pi / 2)):
        tiles = []
        for i in chosen:
            at = pose(frames[i])["pelvis"]
            camera.location = Vector((at[0], -at[2], 1.0)) + offset
            camera.rotation_euler = (math.pi / 2, 0.0, turn)
            tiles.append(str(out / f"{clip['name']}.{view}.{i:03d}.png"))
            scene.render.filepath = tiles[-1]
            bpy.ops.render.render(write_still=True)
        row = str(out / f"{clip['name']}.{view}.png")
        subprocess.run(["magick", *tiles, "+append", row], check=True)
        rows.append(row)
subprocess.run(["magick", *rows, "-append", str(out / "sheet.jpg")], check=True)
