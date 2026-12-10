"""Step 3a': bake the draped garments' high-resolution folds into tangent-space normals on the runtime meshes.

blender -b --python-exit-code 1 --python Tools/MatchViewer3D/ProAthlete/bake_folds.py
Reads Pro-Athlete/uv.blend (runtime garments with atlas UVs, plus the 'HI <garment>' drapes kept by build_kit.py),
writes folds-normal.png (4096 x 2048, the top half of the atlas that holds the jersey and shorts tiles, Blender OpenGL convention) for paint_atlas.py.
The bake is the only place cloth folds finer than the runtime edges enter the game; nothing is painted by hand.
"""
import importlib.util, json, sys
from pathlib import Path
import bpy, bmesh
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode = True
spec = importlib.util.spec_from_file_location('pa_common', Path(__file__).with_name('common.py'))
C = importlib.util.module_from_spec(spec); spec.loader.exec_module(C)
PARAMS = json.loads(C.PARAMS_PATH.read_text())
B = PARAMS.get('foldBake', {'cage': .02, 'ray': .04, 'samples': 4})

bpy.ops.wm.open_mainfile(filepath=str(C.OUT / 'uv.blend'))
scene = bpy.context.scene
scene.render.engine = 'CYCLES'
scene.cycles.samples = B['samples']
scene.cycles.device = 'CPU'
scene.render.bake.use_selected_to_active = True
scene.render.bake.cage_extrusion = B['cage']
scene.render.bake.max_ray_distance = B['ray']
scene.render.bake.normal_space = 'TANGENT'
scene.render.bake.margin = 8
scene.render.bake.use_clear = False

SIZE = 4096
img = bpy.data.images.new('folds', SIZE, SIZE // 2, alpha=True, float_buffer=False)
img.colorspace_settings.name = 'Non-Color'
# Transparent background marks texels no garment covers, so paint_atlas keeps its own normals there.
img.pixels.foreach_set([0.5, 0.5, 1.0, 0.0] * (SIZE * SIZE // 2))

skin = bpy.data.objects['FE Skin'].data
skin_bvh = BVHTree.FromPolygons([v.co.copy() for v in skin.vertices], [tuple(p.vertices) for p in skin.polygons])


def drop_inner_shell(obj):
    """Delete (in memory only; uv.blend is not saved) the solidified garment's inner shell before baking.

    Rays cast from the inner shell along its inward normal find the drape from behind and bake inverted normals;
    stepping a face along its normal brings an inner face closer to the body and an outer face farther away.
    """
    bm = bmesh.new(); bm.from_mesh(obj.data)
    inner = []
    for f in bm.faces:
        c = f.calc_center_median()
        here = skin_bvh.find_nearest(c)[3]
        ahead = skin_bvh.find_nearest(c + f.normal * .004)[3]
        if here is not None and ahead is not None and ahead < here:
            inner.append(f)
    bmesh.ops.delete(bm, geom=inner, context='FACES')
    bm.to_mesh(obj.data); bm.free()
    return len(inner)


baked = []
for name in ('FE Jersey', 'FE Shorts'):
    low, hi = bpy.data.objects.get(name), bpy.data.objects.get('HI ' + name)
    if low is None or hi is None:
        continue
    drop_inner_shell(low)
    # The garment tiles sit in the atlas top rows, Blender V 0.5..1; the bake image covers exactly that half.
    uv = low.data.uv_layers['Atlas']
    bake_uv = low.data.uv_layers.new(name='FoldBake')
    for src, dst in zip(uv.data, bake_uv.data):
        dst.uv = (src.uv.x, (src.uv.y - .5) * 2)
    low.data.uv_layers.active = bake_uv
    for m in low.data.materials:
        m.use_nodes = True
        nt = m.node_tree
        node = nt.nodes.new('ShaderNodeTexImage'); node.image = img
        nt.nodes.active = node
    for o in scene.objects:
        o.select_set(False)
    hi.hide_set(False); hi.hide_render = False
    hi.select_set(True); low.select_set(True)
    bpy.context.view_layer.objects.active = low
    # The runtime garment is solidified; only its outer shell faces the camera, but baking every face keeps the
    # inner shell's normals consistent with the outer ones at hems and sleeve openings.
    bpy.ops.object.bake(type='NORMAL')
    baked.append(name)
    hi.hide_set(True); hi.hide_render = True
    low.data.uv_layers.active = uv
    low.data.uv_layers.remove(bake_uv)
    for m in low.data.materials:
        for n in [n for n in m.node_tree.nodes if n.type == 'TEX_IMAGE' and n.image == img]:
            m.node_tree.nodes.remove(n)

img.filepath_raw = str(C.OUT / 'folds-normal.png')
img.file_format = 'PNG'
img.save()
print('FOLDS_BAKED', json.dumps({'garments': baked}), flush=True)
