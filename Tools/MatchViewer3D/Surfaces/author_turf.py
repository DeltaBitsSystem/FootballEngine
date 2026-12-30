"""Original pitch turf: thousands of modelled grass blades rendered top-down into a seamless PBR tile.

    blender -b --factory-startup --python Tools/MatchViewer3D/Surfaces/author_turf.py -- [--res 1024] [--samples 16]

The tile covers 1.0 m. Blades are instanced by Geometry Nodes on a seeded point set whose border is repeated on the
opposite side, so blades that cross an edge continue and the crop is seamless by construction.
Passes are lighting-independent (diffuse colour, normals, ambient occlusion), so nothing is baked twice at
runtime. Output: Tools/MatchViewer3D/Surfaces/_passes/{albedo,normal,ao,height}.exr; run turf_pack.py for the PNG sources.
"""

import math
import os
import sys

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
SEED = 9127
TILE = 1.0
# 58 x 58 tillers of 30 shoots (~100,920 blades/m^2): lush, multi-species stadium perennial ryegrass sward.
TUFTS = 58 * 58
BLADES_PER_TUFT = 30
TUFT_RADIUS = 0.0095
STRAW = 0.042
BLADE_HEIGHT = 0.030
# Longest blade reach over the tile border, with margin.
BORDER = 0.06
# Height that maps to one in the height pass; the tallest upright blades just reach it.
CANOPY_HEIGHT = 0.036


def args():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    res = int(a[a.index("--res") + 1]) if "--res" in a else 1024
    samples = int(a[a.index("--samples") + 1]) if "--samples" in a else 16
    return res, samples


def field():
    """Every blade of one tile as arrays: tufts of shoots that splay out from a shared crown.

    Ryegrass grows in tillers, so blades cluster and share a tone. Independent uniform blades average to a flat
    carpet a few centimetres up the mip chain; tufts keep structure at the sizes a broadcast camera resolves."""
    rng = np.random.default_rng(SEED)
    # A jittered grid, not free points: random crowns leave bare holes that the eye finds in every repeat.
    side = math.isqrt(TUFTS)
    grid = np.stack(np.meshgrid(np.arange(side), np.arange(side)), -1).reshape(-1, 2)
    crowns = (grid + rng.uniform(-0.15, 1.15, (TUFTS, 2))) / side * TILE - TILE / 2
    vigour = rng.normal(0, 1, TUFTS)
    tone = rng.normal(0, 1, TUFTS)
    heading = rng.uniform(0, 2 * math.pi, TUFTS)
    owner = np.repeat(np.arange(TUFTS), BLADES_PER_TUFT)
    n = len(owner)
    offset = rng.normal(0, TUFT_RADIUS, (n, 2))
    root = crowns[owner] + offset
    # Wrapped into the tile, so the copies in render() continue every tuft across the border.
    root = (root + TILE / 2) % TILE - TILE / 2
    outward = np.arctan2(offset[:, 1], offset[:, 0])
    # The blade bends towards its own +Y; it splays outward with enough scatter that no rosette reads as a flower.
    yaw = np.where(rng.random(n) < 0.6, outward, heading[owner]) + rng.normal(0, 0.8, n) - math.pi / 2
    tilt = np.clip(rng.normal(0.62, 0.28, n), 0.05, 1.25)
    scale = np.clip(1 + 0.12 * vigour[owner] + rng.normal(0, 0.16, n), 0.55, 1.45)
    shade = np.clip(0.48 + 0.13 * tone[owner] + rng.normal(0, 0.17, n), 0, 0.93)
    # A few shoots per hundred have died back to straw, as in any mown sward.
    shade[rng.random(n) < STRAW] = 1.0
    return root, np.stack([-tilt, np.zeros(n), yaw], 1), scale, shade


def _blade_material():
    mat = bpy.data.materials.new("blade")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    # Per-blade pigment: deep chlorophyll old blades, rich match ryegrass, fresh lime shoots, dry tips, and straw.
    attr = nt.nodes.new("ShaderNodeAttribute")
    attr.attribute_type = "INSTANCER"
    attr.attribute_name = "shade"
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    e = ramp.color_ramp.elements
    e[0].position, e[0].color = 0.0, (0.022, 0.052, 0.010, 1)
    e[1].position, e[1].color = 1.0, (0.240, 0.190, 0.082, 1)
    for position, colour in (
        (0.32, (0.044, 0.090, 0.017, 1)),
        (0.62, (0.072, 0.128, 0.027, 1)),
        (0.91, (0.124, 0.192, 0.046, 1)),
        (0.955, (0.178, 0.172, 0.066, 1)),
    ):
        e.new(position).color = colour
    nt.links.new(attr.outputs["Fac"], ramp.inputs["Fac"])
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(tc.outputs["Object"], sep.inputs[0])
    # The sheath at the foot of a blade is paler and yellower pigment, not shadow.
    sheath = nt.nodes.new("ShaderNodeMapRange")
    sheath.inputs["From Max"].default_value = 0.011
    sheath.inputs["To Min"].default_value = 0.48
    sheath.inputs["To Max"].default_value = 0.0
    nt.links.new(sep.outputs["Z"], sheath.inputs["Value"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    nt.links.new(sheath.outputs["Result"], mix.inputs[0])
    nt.links.new(ramp.outputs["Color"], mix.inputs[6])
    mix.inputs[7].default_value = (0.108, 0.122, 0.044, 1)
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.76
    return mat


def blade_collection():
    """Three distinct ryegrass blade variants: slender young shoot, arched mature folded leaf, and broader mown leaf."""
    col = bpy.data.collections.new("blades")
    bpy.context.scene.collection.children.link(col)
    mat = _blade_material()
    specs = (
        # (name, base_w, tip_w, bend, height, fold, twist, mown_tip)
        ("blade_shoot", 0.00145, 0.00012, 0.0065, BLADE_HEIGHT * 1.06, 0.28, 0.0003, False),
        ("blade_mature", 0.00185, 0.00018, 0.0110, BLADE_HEIGHT * 1.00, 0.30, -0.0005, False),
        ("blade_mown", 0.00215, 0.00095, 0.0135, BLADE_HEIGHT * 0.88, 0.24, 0.0006, True),
    )
    seg = 6
    for name, base_w, tip_w, bend_amt, h, fold, twist, mown_tip in specs:
        me = bpy.data.meshes.new(name)
        verts, faces = [], []
        for i in range(seg + 1):
            t = i / seg
            taper = (1.0 - 0.55 * t ** 1.4) if mown_tip else (1.0 - t ** 2.1)
            w = (base_w - tip_w) * taper + tip_w
            bend = bend_amt * (t ** 2.15)
            sway = twist * math.sin(t * math.pi)
            z = h * t * (1.0 - 0.06 * t * t)
            # Folded V-profile gives each blade half its own normal so sunlight catches individual leaves.
            verts += [(-w + sway, bend, z), (sway, bend - fold * w, z), (w + sway, bend, z)]
        for i in range(seg):
            a = i * 3
            faces += [(a, a + 1, a + 4, a + 3), (a + 1, a + 2, a + 5, a + 4)]
        me.from_pydata(verts, [], faces)
        for p in me.polygons:
            p.use_smooth = True
        me.materials.append(mat)
        obj = bpy.data.objects.new(name, me)
        col.objects.link(obj)
        obj.hide_render = True
    return col


def soil():
    me = bpy.data.meshes.new("soil")
    h = TILE * 1.5
    me.from_pydata([(-h, -h, 0), (h, -h, 0), (h, h, 0), (-h, h, 0)], [], [(0, 1, 2, 3)])
    obj = bpy.data.objects.new("soil", me)
    bpy.context.scene.collection.objects.link(obj)
    mat = bpy.data.materials.new("thatch")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.inputs["Scale"].default_value = 60.0
    n.inputs["Detail"].default_value = 8.0
    r = nt.nodes.new("ShaderNodeValToRGB")
    r.color_ramp.elements[0].color = (0.030, 0.026, 0.014, 1)
    r.color_ramp.elements[1].color = (0.085, 0.070, 0.036, 1)
    nt.links.new(n.outputs["Fac"], r.inputs["Fac"])
    nt.links.new(r.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.95
    me.materials.append(mat)
    return obj


def blades(blade_col):
    """The tile's blades and every copy that reaches over its border, instanced across 3 blade variants."""
    root, rotation, scale, shade = field()
    rng_var = np.random.default_rng(SEED + 31)
    # 35% slender young shoots, 40% mature folded ryegrass, 25% freshly mown wider blades.
    variant = rng_var.choice(3, size=len(root), p=[0.35, 0.40, 0.25]).astype(np.int32)
    points, rotations, scales, shades, variants = [], [], [], [], []
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            moved = root + np.array([dx, dy]) * TILE
            # Copies carry the same pose & variant, so a blade that crosses an edge meets its twin.
            near = np.all(np.abs(moved) < TILE / 2 + BORDER, axis=1)
            points.append(np.column_stack([moved[near], np.zeros(near.sum())]))
            rotations.append(rotation[near]); scales.append(scale[near]); shades.append(shade[near])
            variants.append(variant[near])
    points, rotations = np.concatenate(points), np.concatenate(rotations)
    scales, shades, variants = np.concatenate(scales), np.concatenate(shades), np.concatenate(variants)
    me = bpy.data.meshes.new("field")
    me.vertices.add(len(points))
    me.vertices.foreach_set("co", points.astype(np.float32).ravel())
    for name, kind, field_name, values in (("pose", "FLOAT_VECTOR", "vector", rotations), ("size", "FLOAT", "value", scales),
                                           ("tone", "FLOAT", "value", shades), ("variant", "INT", "value", variants)):
        me.attributes.new(name, kind, "POINT").data.foreach_set(field_name, values.ravel())
    obj = bpy.data.objects.new("field", me)
    bpy.context.scene.collection.objects.link(obj)
    gn = bpy.data.node_groups.new("turf", "GeometryNodeTree")
    gn.interface.new_socket("Geometry", in_out="INPUT", socket_type="NodeSocketGeometry")
    gn.interface.new_socket("Geometry", in_out="OUTPUT", socket_type="NodeSocketGeometry")
    N, L = gn.nodes, gn.links
    gi, go = N.new("NodeGroupInput"), N.new("NodeGroupOutput")

    def named(name, kind):
        node = N.new("GeometryNodeInputNamedAttribute")
        node.data_type = kind
        node.inputs["Name"].default_value = name
        return node.outputs["Attribute"]

    inst = N.new("GeometryNodeInstanceOnPoints")
    inst.inputs["Pick Instance"].default_value = True
    info = N.new("GeometryNodeCollectionInfo")
    info.inputs["Collection"].default_value = blade_col
    info.inputs["Separate Children"].default_value = True
    L.new(gi.outputs[0], inst.inputs["Points"])
    L.new(info.outputs["Instances"], inst.inputs["Instance"])
    L.new(named("variant", "INT"), inst.inputs["Instance Index"])
    L.new(named("pose", "FLOAT_VECTOR"), inst.inputs["Rotation"])
    L.new(named("size", "FLOAT"), inst.inputs["Scale"])
    store = N.new("GeometryNodeStoreNamedAttribute")
    store.data_type = "FLOAT"
    store.domain = "INSTANCE"
    store.inputs["Name"].default_value = "shade"
    L.new(inst.outputs[0], store.inputs["Geometry"])
    L.new(named("tone", "FLOAT"), store.inputs["Value"])
    L.new(store.outputs[0], go.inputs[0])
    obj.modifiers.new("turf", "NODES").node_group = gn
    print("BLADES", len(root), "with borders", len(points))
    return obj


def _albedo_as_emission():
    """Every material shows its base colour as emission: an exact, lighting-free albedo render."""
    for mat in bpy.data.materials:
        if not mat.use_nodes:
            continue
        nt = mat.node_tree
        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
        out = next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"), None)
        if bsdf is None or out is None:
            continue
        em = nt.nodes.new("ShaderNodeEmission")
        sock = bsdf.inputs["Base Color"]
        if sock.links:
            nt.links.new(sock.links[0].from_socket, em.inputs["Color"])
        else:
            em.inputs["Color"].default_value = sock.default_value
        nt.links.new(em.outputs[0], out.inputs["Surface"])


def _override(kind):
    mat = bpy.data.materials.new(f"override_{kind}")
    mat.use_nodes = True
    nt = mat.node_tree
    out = nt.nodes["Material Output"]
    em = nt.nodes.new("ShaderNodeEmission")
    if kind == "normal":
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        vm = nt.nodes.new("ShaderNodeVectorMath")
        vm.operation = "MULTIPLY_ADD"
        vm.inputs[1].default_value = (0.5, 0.5, 0.5)
        vm.inputs[2].default_value = (0.5, 0.5, 0.5)
        nt.links.new(geo.outputs["Normal"], vm.inputs[0])
        nt.links.new(vm.outputs[0], em.inputs["Color"])
    elif kind == "height":
        # The pitch shader marches the view ray through this canopy height (PitchSurface.wgsl).
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        sep = nt.nodes.new("ShaderNodeSeparateXYZ")
        scale = nt.nodes.new("ShaderNodeMath")
        scale.operation = "DIVIDE"
        scale.inputs[1].default_value = CANOPY_HEIGHT
        nt.links.new(geo.outputs["Position"], sep.inputs[0])
        nt.links.new(sep.outputs["Z"], scale.inputs[0])
        nt.links.new(scale.outputs[0], em.inputs["Color"])
    else:
        ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
        # Occlusion at blade scale: the crevices between shoots, not the whole tile.
        ao.inputs["Distance"].default_value = 0.02
        ao.samples = 16
        nt.links.new(ao.outputs["AO"], em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    return mat


def render(res, samples):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.seed = SEED
    scene.render.resolution_x = scene.render.resolution_y = res
    scene.view_settings.view_transform = "Standard"
    scene.render.image_settings.file_format = "OPEN_EXR"
    scene.render.image_settings.color_depth = "32"
    world = bpy.data.worlds.new("w")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.0
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = TILE
    cam.location = (0, 0, 1.0)
    scene.collection.objects.link(cam)
    scene.camera = cam
    vl = scene.view_layers[0]
    for kind in ("normal", "ao", "height"):
        vl.material_override = _override(kind)
        scene.render.filepath = os.path.join(HERE, "_passes", f"{kind}.exr")
        bpy.ops.render.render(write_still=True)
    vl.material_override = None
    _albedo_as_emission()
    scene.render.filepath = os.path.join(HERE, "_passes", "albedo.exr")
    bpy.ops.render.render(write_still=True)


def main():
    res, samples = args()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    soil()
    blades(blade_collection())
    render(res, samples)
    print("TURF_BUILT", res)


main()
