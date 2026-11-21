"""Blender side of the asset bench: build the asset from its source, render it from the game cameras and from
inspection angles, and measure it. Run through bench.py, which composes the sheet and the report.

    blender -b --factory-startup --python Tools/AssetBench/render_views.py -- BRIEF.json OUT_DIR [--draft]
"""

import json
import math
import os
import sys

import bmesh
import bpy
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Euler, Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
KIT_TOOLS = os.path.join(ROOT, "Tools", "MatchViewer3D", "StadiumKit")
KIT_OUT = os.path.join(ROOT, "FootballEngine.Client", "Assets", "MatchViewer", "StadiumKit")
sys.path.insert(0, HERE)
sys.path.insert(0, KIT_TOOLS)

import game_cameras as gc  # noqa: E402

# Mirrors kit.json's lodRule; the bench shows each game view with the LOD the runtime would draw there. A brief
# overrides it with `lodDistances` when its asset has its own rule (players).
LOD_DISTANCE = [0.0, 40.0, 110.0]
GAME_W, GAME_H = 1920, 1080


def lod_for(distance):
    return max(i for i, d in enumerate(LOD_DISTANCE) if d <= distance)


# ---- source loading -------------------------------------------------------------------------------------------


class KitSource:
    """A stadium kit piece built by kit_pieces.py with the kit's own baked materials, as the runtime draws it."""

    def __init__(self):
        import build_kit as bk  # noqa: PLC0415  (needs bpy, so imported inside Blender only)
        from kit_geo import shade_auto_smooth  # noqa: PLC0415
        import kit_pieces as kp  # noqa: PLC0415

        self.bk, self.kp, self.smooth = bk, kp, shade_auto_smooth
        self.tex_dir = os.path.join(KIT_OUT, "Textures")
        self.mats = {}

    def build(self, piece, lod, name):
        b = self.kp.PIECES[piece](lod)
        for mid in b.materials:
            if mid not in self.mats:
                self.mats[mid] = self.bk.textured_material(mid, self.tex_dir)
        b.name = name
        obj = b.build(self.mats)
        self.smooth(obj, 40.0)
        return obj


def build_lods(source, spec, tag):
    if spec["kind"] == "character":
        import character  # noqa: PLC0415  (needs bpy)
        record = character.first_record(source, spec.get("pose"))
        return [source.bake(lod, record, f"{tag}.lod{lod}", None) for lod in range(3)]
    if spec["kind"] != "kit-piece":
        raise SystemExit(f"unsupported source kind {spec['kind']}")
    return [source.build(spec["piece"], lod, f"{tag}.lod{lod}") for lod in range(3)]


def make_source(spec):
    if spec["kind"] == "character":
        import character  # noqa: PLC0415
        return character.CharacterSource(spec)
    return KitSource()


# ---- scene ----------------------------------------------------------------------------------------------------


def material(name, colour, roughness, metallic=0.0, emission=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = m.node_tree.nodes["Principled BSDF"]
    p.inputs["Base Color"].default_value = (*colour, 1)
    p.inputs["Roughness"].default_value = roughness
    p.inputs["Metallic"].default_value = metallic
    if emission:
        p.inputs["Emission Color"].default_value = (*colour, 1)
        p.inputs["Emission Strength"].default_value = emission
    return m


def mesh_object(name, verts, faces, mat):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.materials.append(mat)
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def strip(name, a, b, width, mat, z=0.004):
    a, b = Vector((*a, z)), Vector((*b, z))
    n = Vector((-(b - a).y, (b - a).x, 0)).normalized() * width / 2
    return mesh_object(name, [a - n, b - n, b + n, a + n], [(0, 1, 2, 3)], mat)


def turf_material():
    """The game's own turf maps at their 1 m tile, so a close view judges the asset against the grass players see."""
    src = os.path.join(ROOT, "Tools", "MatchViewer3D", "Surfaces")
    m = bpy.data.materials.new("bench.turf")
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    coord = nt.nodes.new("ShaderNodeTexCoord")

    def img(name, colour):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = bpy.data.images.load(os.path.join(src, f"turf_{name}.png"), check_existing=True)
        n.image.colorspace_settings.name = "sRGB" if colour else "Non-Color"
        nt.links.new(coord.outputs["Object"], n.inputs["Vector"])
        return n

    nt.links.new(img("albedo", True).outputs["Color"], bsdf.inputs["Base Color"])
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(img("arm", False).outputs["Color"], sep.inputs[0])
    nt.links.new(sep.outputs["Green"], bsdf.inputs["Roughness"])
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(img("normal", False).outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return m


def pitch_context(stand_in=True):
    """Pitch, regulation lines, a 1.85 m player stand-in and a ball: scale references the eye trusts."""
    grass = turf_material()
    mesh_object("bench.pitch", [(-70, -50, 0), (70, -50, 0), (70, 50, 0), (-70, 50, 0)], [(0, 1, 2, 3)], grass)
    line = material("bench.line", (0.82, 0.82, 0.8), 0.7)
    L, W, w = 52.5, 34.0, 0.12
    strip("line.goal", (L, -W), (L, W), w, line)
    strip("line.touch", (-L, W), (L, W), w, line)
    strip("line.half", (0, -W), (0, W), w, line)
    strip("line.goal.far", (-L, -W), (-L, W), w, line)
    for end in (1, -1):
        for depth, half in ((5.5, 9.16), (16.5, 20.16)):
            strip("box.a", (end * L, -half), (end * (L - depth), -half), w, line)
            strip("box.b", (end * L, half), (end * (L - depth), half), w, line)
            strip("box.c", (end * (L - depth), -half), (end * (L - depth), half), w, line)
    if stand_in:
        skin = material("bench.mannequin", (0.18, 0.2, 0.24), 0.6)
        bpy.ops.mesh.primitive_cylinder_add(radius=0.2, depth=1.85, location=(-L + 4.0, 2.2, 0.925))
        bpy.context.active_object.data.materials.append(skin)
        bpy.context.active_object.name = "bench.mannequin"
    ball = material("bench.ball", (0.8, 0.8, 0.78), 0.4)
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.11, location=(-L + 6.0, -1.0, 0.11))
    bpy.context.active_object.data.materials.append(ball)


def daylight(scene, sun_yaw=150.0):
    world = bpy.data.worlds.new("bench.world")
    scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    sky = nt.nodes.new("ShaderNodeTexSky")
    nt.links.new(sky.outputs[0], nt.nodes["Background"].inputs[0])
    nt.nodes["Background"].inputs[1].default_value = 0.3
    sun = bpy.data.objects.new("bench.sun", bpy.data.lights.new("bench.sun", "SUN"))
    sun.data.energy = 4.0
    sun.data.angle = math.radians(1.0)
    # About 48 degrees high, from behind the broadcast side: the art direction's judging light. A character brief
    # may turn it so its eye-level views face the sun; a face is judged lit, not only against the light.
    sun.rotation_euler = (math.radians(42), 0, math.radians(sun_yaw))
    scene.collection.objects.link(sun)
    scene.view_settings.view_transform = "AgX"
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.film_transparent = False


def camera(scene):
    cam = bpy.data.objects.new("bench.cam", bpy.data.cameras.new("bench.cam"))
    cam.data.sensor_fit = "VERTICAL"
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def aim(cam, position, target, fov, near=0.05, far=600.0):
    cam.location = Vector(position)
    cam.rotation_euler = (Vector(target) - Vector(position)).to_track_quat("-Z", "Y").to_euler()
    cam.data.angle = fov
    cam.data.clip_start = near
    cam.data.clip_end = far


def render(scene, path, w, h):
    scene.render.resolution_x, scene.render.resolution_y = w, h
    scene.render.resolution_percentage = 100
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    return Vector(map(min, *pts)), Vector(map(max, *pts))


def projected_rect(scene, cam, obj, w, h):
    """Pixel rectangle the object's bounds cover in a w x h frame, clipped to the frame; None if behind or out."""
    pts = [world_to_camera_view(scene, cam, obj.matrix_world @ Vector(c)) for c in obj.bound_box]
    if any(p.z <= 0 for p in pts):
        return None
    xs = [p.x * w for p in pts]
    ys = [(1 - p.y) * h for p in pts]
    x0, x1 = max(0, min(xs)), min(w, max(xs))
    y0, y1 = max(0, min(ys)), min(h, max(ys))
    if x1 <= x0 or y1 <= y0:
        return None
    return [round(x0), round(y0), round(x1), round(y1)]


# ---- measurement ----------------------------------------------------------------------------------------------


def health(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    nonmanifold = sum(1 for e in bm.edges if len(e.link_faces) > 2)
    degenerate = sum(1 for f in bm.faces if f.calc_area() < 1e-9)
    loose = sum(1 for v in bm.verts if not v.link_faces)
    bm.free()
    lo = Vector(map(min, *[v.co for v in obj.data.vertices]))
    hi = Vector(map(max, *[v.co for v in obj.data.vertices]))
    return {
        "triangles": sum(len(p.vertices) - 2 for p in obj.data.polygons),
        "vertices": len(obj.data.vertices),
        "materials": sorted(s.material["fe_material"] if "fe_material" in s.material else s.material.name
                            for s in obj.material_slots if s.material),
        "boundaryEdges": boundary,
        "nonManifoldEdges": nonmanifold,
        "degenerateFaces": degenerate,
        "looseVertices": loose,
        "boundsMin": [round(c, 4) for c in lo],
        "boundsMax": [round(c, 4) for c in hi],
    }


def render_motion(scene, cam, source, brief, subject, piece_to_world, out, draft):
    """Motion strips: the athlete posed frame by frame from a database clip, seen by a person on the pitch.

    Each frame is re-centred on the athlete (the clip's travel is removed) so stride, foot contact and weight shift
    are compared at the same scale; the ground grid still shows whether a planted foot slides.
    """
    strips = brief.get("motionStrips", [])
    if not strips:
        return None
    for o in subject:
        o.hide_render = True
    sw, sh = (480, 640) if draft else (960, 1280)
    result = []
    for strip in strips:
        records = source.records(strip["clip"])
        frames = strip.get("frames") or list(range(0, len(records), max(1, len(records) // 8)))[:8]
        cam.data.lens = strip.get("lens", 50.0)
        pos = piece_to_world @ Vector(strip["position"])
        target = piece_to_world @ Vector(strip["target"])
        cam.location = pos
        cam.rotation_euler = (target - pos).to_track_quat("-Z", "Y").to_euler()
        names = []
        for k, frame in enumerate(frames):
            rec = records[min(frame, len(records) - 1)]
            obj = source.bake(0, rec, f"motion.{strip['name']}.{k}", piece_to_world)
            render(scene, os.path.join(out, "views", f"motion-{strip['name']}-{k:02d}.png"), sw, sh)
            names.append(f"motion-{strip['name']}-{k:02d}")
            bpy.data.objects.remove(obj, do_unlink=True)
        result.append({"name": strip["name"], "clip": strip["clip"], "frames": frames, "tiles": names})
    for o in subject[:1]:
        o.hide_render = False
    return result


# ---- main -----------------------------------------------------------------------------------------------------


def place(objs, placement):
    m = Matrix.Translation(Vector(placement["position"])) @ Euler(
        (0, 0, math.radians(placement.get("yawDegrees", 0.0)))).to_matrix().to_4x4()
    for o in objs:
        o.matrix_world = m


def show_only(groups, lods):
    for group, lod in zip(groups, lods):
        for i, o in enumerate(group):
            o.hide_render = i != lod


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    brief = json.load(open(argv[0]))
    out = argv[1]
    draft = "--draft" in argv
    os.makedirs(os.path.join(out, "views"), exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    daylight(scene, brief.get("sunYawDegrees", 150.0))
    scene.eevee.taa_render_samples = 16 if draft else 64
    if "lodDistances" in brief:
        LOD_DISTANCE[:] = brief["lodDistances"]
    pitch_context(stand_in=brief["source"]["kind"] != "character")
    source = make_source(brief["source"])
    subject = build_lods(source, brief["source"], brief["id"])
    context = [build_lods(make_source(spec) if spec["kind"] != brief["source"]["kind"] else source, spec, f"ctx{i}")
               for i, spec in enumerate(brief.get("with", []))]
    for group in [subject, *context]:
        place(group, brief["placement"])
    bpy.context.view_layer.update()
    cam = camera(scene)
    metrics = {"id": brief["id"], "lods": [health(o) for o in subject], "views": []}
    scale = 0.5 if draft else 1.0
    gw, gh = int(GAME_W * scale), int(GAME_H * scale)

    for view in brief.get("gameViews", []):
        pos, target, fov = gc.frame(view["camera"], GAME_W / GAME_H, view["focus"])
        pos, target = gc.to_blender(pos), gc.to_blender(target)
        aim(cam, pos, target, fov, near=0.1, far=500.0)
        lo, hi = world_bounds(subject[0])
        distance = (Vector(pos) - (lo + hi) / 2).length
        lod = lod_for(distance)
        show_only([subject, *context], [lod] * (1 + len(context)))
        bpy.context.view_layer.update()
        name = f"game-{view['camera']}-{view.get('label', 'view')}"
        render(scene, os.path.join(out, "views", name + ".png"), gw, gh)
        rect = projected_rect(scene, cam, subject[0], GAME_W, GAME_H)
        px_per_m = GAME_H / (2 * distance * math.tan(fov / 2))
        metrics["views"].append({"name": name, "camera": view["camera"], "distance": round(distance, 2), "lod": lod,
                                 "pixelsPerMetre1080p": round(px_per_m, 1), "rect1080p": rect,
                                 "renderScale": scale})

    # Inspection views: always LOD0 and the full-resolution context pieces, from the asset's own frame.
    show_only([subject, *context], [0] * (1 + len(context)))
    lo, hi = world_bounds(subject[0])
    centre, radius = (lo + hi) / 2, (hi - lo).length / 2
    yaw = math.radians(brief["placement"].get("yawDegrees", 0.0))
    facing = Matrix.Rotation(yaw, 3, "Z") @ Vector((0, 1, 0))
    side = Matrix.Rotation(yaw, 3, "Z") @ Vector((1, 0, 0))
    up = Vector((0, 0, 1))
    hero = [("front-three-quarter", facing + side * 0.6 + up * 0.35),
            ("rear-three-quarter", -facing - side * 0.7 + up * 0.4),
            ("side", side + up * 0.08),
            ("top", up + facing * 0.02)]
    iw, ih = (800, 600) if draft else (1400, 1050)
    fov = math.radians(35)
    for name, d in hero:
        d = d.normalized()
        aim(cam, centre + d * radius / math.sin(fov / 2) * 1.08, centre, fov, near=radius * 0.01)
        render(scene, os.path.join(out, "views", f"inspect-{name}.png"), iw, ih)

    piece_to_world = subject[0].matrix_world
    for detail in brief.get("details", []):
        p = piece_to_world @ Vector(detail["point"])
        d = (piece_to_world.to_3x3() @ Vector(detail.get("direction", (0.7, 1.0, 0.5)))).normalized()
        size = detail.get("size", 0.6)
        aim(cam, p + d * size / math.tan(fov / 2), p, fov, near=0.01)
        render(scene, os.path.join(out, "views", f"detail-{detail['name']}.png"), iw, ih)

    # Eye-level views: a person standing on the pitch with a normal lens, the way the asset is really looked at.
    mannequin = bpy.data.objects.get("bench.mannequin")
    if mannequin:
        mannequin.hide_render = True
    ew, eh = (1280, 720) if draft else (2560, 1440)
    scene.eevee.taa_render_samples = 32 if draft else 128
    cam.data.sensor_fit = "HORIZONTAL"
    for eye in brief.get("eyeViews", []):
        pos = piece_to_world @ Vector(eye["position"])
        target = piece_to_world @ Vector(eye["target"])
        cam.location = pos
        cam.rotation_euler = (target - pos).to_track_quat("-Z", "Y").to_euler()
        cam.data.lens = eye.get("lens", 35.0)
        cam.data.clip_start, cam.data.clip_end = 0.02, 500.0
        render(scene, os.path.join(out, "views", f"eye-{eye['name']}.png"), ew, eh)
    motion = render_motion(scene, cam, source, brief, subject, piece_to_world, out, draft)
    if motion:
        metrics["motion"] = motion
    cam.data.sensor_fit = "VERTICAL"
    if mannequin:
        mannequin.hide_render = False
    scene.eevee.taa_render_samples = 16 if draft else 64

    # LOD lineup: each level from the same oblique view, so a lost silhouette is obvious side by side.
    d = (facing + side * 0.6 + up * 0.35).normalized()
    aim(cam, centre + d * radius / math.sin(fov / 2) * 1.08, centre, fov, near=radius * 0.01)
    for lod in range(3):
        show_only([subject, *context], [lod] * (1 + len(context)))
        render(scene, os.path.join(out, "views", f"lod-{lod}.png"), iw // 2, ih // 2)

    json.dump(metrics, open(os.path.join(out, "metrics.json"), "w"), indent=1)
    print("bench: rendered", out)


main()
