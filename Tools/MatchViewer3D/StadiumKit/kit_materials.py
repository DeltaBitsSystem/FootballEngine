"""Original stadium material library.

Every tile is generated from Blender procedural nodes authored here, baked with Cycles and made seamless
offline, so the runtime pixels are project-owned. Run through build_kit.py; nothing here downloads.
"""

import os

import bpy
import numpy as np

RES = 1024


def _nodes(mat):
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return nt, bsdf


def _coord(nt, scale):
    # Texture space spans one tile; `scale` converts it to metres so feature sizes are physical.
    tc = nt.nodes.new("ShaderNodeTexCoord")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (scale, scale, scale)
    nt.links.new(tc.outputs["UV"], mp.inputs["Vector"])
    return mp.outputs["Vector"]


def _noise(nt, vec, scale, detail=6.0, rough=0.55, dim=3):
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.noise_dimensions = "3D"
    n.inputs["Scale"].default_value = scale
    n.inputs["Detail"].default_value = detail
    n.inputs["Roughness"].default_value = rough
    nt.links.new(vec, n.inputs["Vector"])
    return n.outputs["Fac"]


def _ramp(nt, fac, stops):
    r = nt.nodes.new("ShaderNodeValToRGB")
    els = r.color_ramp.elements
    while len(els) > 2:
        els.remove(els[-1])
    for i, (pos, col) in enumerate(stops):
        e = els[i] if i < len(els) else els.new(pos)
        e.position = pos
        e.color = col
    nt.links.new(fac, r.inputs["Fac"])
    return r.outputs["Color"]


def _math(nt, op, a, b=None):
    m = nt.nodes.new("ShaderNodeMath")
    m.operation = op
    for i, v in enumerate((a, b)):
        if v is None:
            continue
        if isinstance(v, (int, float)):
            m.inputs[i].default_value = v
        else:
            nt.links.new(v, m.inputs[i])
    return m.outputs[0]


def _bump(nt, height, strength, distance):
    b = nt.nodes.new("ShaderNodeBump")
    b.inputs["Strength"].default_value = strength
    b.inputs["Distance"].default_value = distance
    nt.links.new(height, b.inputs["Height"])
    return b.outputs["Normal"]


def _mix(nt, a, b, fac):
    m = nt.nodes.new("ShaderNodeMix")
    m.data_type = "RGBA"
    for i, v in ((0, fac), (6, a), (7, b)):
        if isinstance(v, (int, float)):
            m.inputs[i].default_value = v
        elif isinstance(v, tuple):
            m.inputs[i].default_value = v
        else:
            nt.links.new(v, m.inputs[i])
    return m.outputs[2]


# ---- material recipes -------------------------------------------------------------------------------
# Each returns (tile_metres, metallic, builder) where builder wires the principled node.


def concrete(nt, bsdf, tile):
    # Architectural precast stadium concrete: subtle chamfered 1.0 m panel reveals, recessed tie-rod dimples,
    # mineral aggregate pores, and light rainwater weathering — strictly within ART_DIRECTION linear ranges (0.40..0.56).
    v = _coord(nt, tile)
    big = _noise(nt, v, 0.75, 4, 0.5)
    mid = _noise(nt, v, 4.8, 8, 0.62)
    pores = _noise(nt, v, 95.0, 2, 0.45)
    # Periodic 1.0 m x 1.0 m soft chamfered architectural precast reveal (subtle normal groove, NOT a harsh dark grid).
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(v, sep.inputs[0])
    fx = _math(nt, "FRACT", sep.outputs["X"])
    fy = _math(nt, "FRACT", sep.outputs["Y"])
    dx_seam = _math(nt, "MINIMUM", fx, _math(nt, "SUBTRACT", 1.0, fx))
    dy_seam = _math(nt, "MINIMUM", fy, _math(nt, "SUBTRACT", 1.0, fy))
    d_seam = _math(nt, "MINIMUM", dx_seam, dy_seam)
    # Smooth triangular chamfer groove over 0..10 mm so edges catch grazing light softly instead of drawing black lines.
    seam_chamfer = _math(nt, "MAXIMUM", 0.0, _math(nt, "SUBTRACT", 1.0, _math(nt, "DIVIDE", d_seam, 0.010)))
    # Subtle formwork tie-rod cone dimples centered at (0.5, 0.5) inside each 1.0 m panel
    tx = _math(nt, "SUBTRACT", fx, 0.5)
    ty = _math(nt, "SUBTRACT", fy, 0.5)
    tie_r2 = _math(nt, "ADD", _math(nt, "MULTIPLY", tx, tx), _math(nt, "MULTIPLY", ty, ty))
    tie_mask = _math(nt, "MAXIMUM", 0.0, _math(nt, "SUBTRACT", 1.0, _math(nt, "DIVIDE", tie_r2, 0.00028)))
    form_indent = _math(nt, "MAXIMUM", seam_chamfer, _math(nt, "MULTIPLY", tie_mask, 0.85))
    # Subtle vertical rain-drip modulation (elongated along Y)
    mp_drip = nt.nodes.new("ShaderNodeMapping")
    mp_drip.inputs["Scale"].default_value = (3.5, 0.45, 1.0)
    nt.links.new(v, mp_drip.inputs["Vector"])
    drip = _noise(nt, mp_drip.outputs["Vector"], 1.0, 5, 0.58)
    stain = _ramp(nt, big, [(0.25, (0.40, 0.398, 0.388, 1)), (0.55, (0.49, 0.488, 0.475, 1)), (0.82, (0.56, 0.556, 0.542, 1))])
    speck = _ramp(nt, mid, [(0.28, (0.91, 0.91, 0.905, 1)), (0.72, (1.05, 1.045, 1.03, 1))])
    m = nt.nodes.new("ShaderNodeMix")
    m.data_type = "RGBA"
    m.blend_type = "MULTIPLY"
    m.inputs[0].default_value = 1.0
    nt.links.new(stain, m.inputs[6])
    nt.links.new(speck, m.inputs[7])
    drip_col = _mix(nt, m.outputs[2], (0.37, 0.37, 0.36, 1), _math(nt, "MULTIPLY", drip, 0.12))
    pit = _math(nt, "GREATER_THAN", pores, 0.72)
    pitted = _mix(nt, drip_col, (0.26, 0.26, 0.25, 1), _math(nt, "MULTIPLY", pit, 0.35))
    # Very subtle joint AO darkening (16%) — precast joints read primarily through chamfered normal relief, not ink lines.
    final_col = _mix(nt, pitted, (0.32, 0.32, 0.31, 1), _math(nt, "MULTIPLY", form_indent, 0.16))
    nt.links.new(final_col, bsdf.inputs["Base Color"])
    rough = _math(nt, "ADD", _math(nt, "MULTIPLY", mid, 0.18), 0.76)
    nt.links.new(rough, bsdf.inputs["Roughness"])
    h_base = _math(nt, "SUBTRACT", _math(nt, "MULTIPLY", mid, 0.42), _math(nt, "MULTIPLY", pit, 0.45))
    h = _math(nt, "SUBTRACT", h_base, _math(nt, "MULTIPLY", form_indent, 0.65))
    nt.links.new(_bump(nt, h, 0.72, 0.014), bsdf.inputs["Normal"])


def painted_steel(nt, bsdf, tile):
    # Silky satin architectural powder coat: fine sub-pixel orange peel (no stucco noise on white goalposts).
    v = _coord(nt, tile)
    peel = _noise(nt, v, 340.0, 2, 0.45)
    wear = _noise(nt, v, 2.5, 5, 0.55)
    bsdf.inputs["Base Color"].default_value = (0.78, 0.78, 0.78, 1)
    nt.links.new(_math(nt, "ADD", _math(nt, "MULTIPLY", wear, 0.07), 0.34), bsdf.inputs["Roughness"])
    nt.links.new(_bump(nt, peel, 0.035, 0.0015), bsdf.inputs["Normal"])


def galvanized(nt, bsdf, tile):
    # Hot-dip galvanized zinc strictly per ART_DIRECTION.md ("Mottled roughness, not mottled colour"):
    # uniform neutral metallic albedo (0.61..0.64), fine 5-8 mm crystalline spangle living in roughness (0.35..0.58) only.
    v = _coord(nt, tile)
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.inputs["Scale"].default_value = 165.0
    nt.links.new(v, vor.inputs["Vector"])
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(vor.outputs["Color"], sep.inputs[0])
    oxide = _noise(nt, v, 6.0, 4, 0.55)
    spangle = _math(nt, "ADD", _math(nt, "MULTIPLY", sep.outputs["Red"], 0.65), _math(nt, "MULTIPLY", oxide, 0.35))
    col = _ramp(nt, oxide, [(0.2, (0.60, 0.61, 0.62, 1)), (0.8, (0.64, 0.65, 0.66, 1))])
    nt.links.new(col, bsdf.inputs["Base Color"])
    bsdf.inputs["Metallic"].default_value = 1.0
    nt.links.new(_math(nt, "ADD", _math(nt, "MULTIPLY", spangle, 0.23), 0.35), bsdf.inputs["Roughness"])
    nt.links.new(_bump(nt, sep.outputs["Green"], 0.04, 0.001), bsdf.inputs["Normal"])


def seat_plastic(nt, bsdf, tile):
    # Injection-molded UV-stabilized stadium polypropylene: subtle pebble texture & satin specular breakup.
    v = _coord(nt, tile)
    grain = _noise(nt, v, 320.0, 3, 0.55)
    sun = _noise(nt, v, 3.2, 4, 0.5)
    col = _ramp(nt, sun, [(0.28, (0.84, 0.84, 0.84, 1)), (0.80, (0.94, 0.94, 0.94, 1))])
    nt.links.new(col, bsdf.inputs["Base Color"])
    nt.links.new(_math(nt, "ADD", _math(nt, "MULTIPLY", sun, 0.14), 0.30), bsdf.inputs["Roughness"])
    nt.links.new(_bump(nt, grain, 0.28, 0.0025), bsdf.inputs["Normal"])


def roof_sheet(nt, bsdf, tile):
    # Trapezoidal profiled steel roof deck at 0.2 m pitch: crisp ribs + subtle directional coil-coat streaking.
    v = _coord(nt, tile)
    wave = nt.nodes.new("ShaderNodeTexWave")
    wave.wave_type = "BANDS"
    wave.bands_direction = "X"
    wave.wave_profile = "SAW"
    wave.inputs["Scale"].default_value = 1.0
    wave.inputs["Distortion"].default_value = 0.0
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (5.0 / 1.0, 1, 1)
    nt.links.new(v, mp.inputs["Vector"])
    nt.links.new(mp.outputs[0], wave.inputs["Vector"])
    rib = _math(nt, "PINGPONG", wave.outputs["Fac"], 0.5)
    streak = _noise(nt, v, 2.0, 6, 0.6)
    col = _ramp(nt, streak, [(0.35, (0.70, 0.72, 0.74, 1)), (0.78, (0.82, 0.83, 0.84, 1))])
    rib_shade = _mix(nt, col, (0.62, 0.64, 0.66, 1), _math(nt, "MULTIPLY", rib, 0.22))
    nt.links.new(rib_shade, bsdf.inputs["Base Color"])
    nt.links.new(_math(nt, "ADD", _math(nt, "MULTIPLY", streak, 0.18), 0.36), bsdf.inputs["Roughness"])
    nt.links.new(_bump(nt, rib, 1.0, 0.024), bsdf.inputs["Normal"])


def rubber_floor(nt, bsdf, tile):
    # Tactile EPDM anti-slip stadium rubber matting: fine granular rubber crumb + subtle anti-slip tread channels.
    v = _coord(nt, tile)
    chips = _noise(nt, v, 150.0, 3, 0.55)
    # 20 subtle anti-slip tread ribs per metre (exact integer per 1.0 m tile -> seamless!)
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(v, sep.inputs[0])
    rib_phase = _math(nt, "FRACT", _math(nt, "MULTIPLY", sep.outputs["X"], 20.0))
    rib = _math(nt, "GREATER_THAN", rib_phase, 0.48)
    col = _ramp(nt, chips, [(0.35, (0.045, 0.047, 0.052, 1)), (0.70, (0.095, 0.098, 0.105, 1))])
    rib_col = _mix(nt, col, (0.032, 0.034, 0.038, 1), _math(nt, "MULTIPLY", rib, 0.25))
    nt.links.new(rib_col, bsdf.inputs["Base Color"])
    rough = _math(nt, "ADD", _math(nt, "MULTIPLY", rib, 0.10), 0.76)
    nt.links.new(rough, bsdf.inputs["Roughness"])
    h = _math(nt, "ADD", _math(nt, "MULTIPLY", chips, 0.65), _math(nt, "MULTIPLY", rib, 0.35))
    nt.links.new(_bump(nt, h, 0.90, 0.008), bsdf.inputs["Normal"])


def led_grid(nt, bsdf, tile):
    # Subpixel triads at 10 mm pitch; the runtime multiplies its emissive content by this mask.
    v = _coord(nt, tile)
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (100.0, 100.0, 1)
    nt.links.new(v, mp.inputs["Vector"])
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(mp.outputs[0], sep.inputs[0])
    fx = _math(nt, "FRACT", sep.outputs[0])
    fy = _math(nt, "FRACT", sep.outputs[1])
    cell = _math(nt, "MULTIPLY", _math(nt, "LESS_THAN", fy, 0.82), _math(nt, "GREATER_THAN", fy, 0.12))
    comb = nt.nodes.new("ShaderNodeCombineColor")
    for i, (lo, hi) in enumerate(((0.05, 0.31), (0.36, 0.62), (0.67, 0.93))):
        band = _math(nt, "MULTIPLY", _math(nt, "GREATER_THAN", fx, lo), _math(nt, "LESS_THAN", fx, hi))
        nt.links.new(_math(nt, "MULTIPLY", band, cell), comb.inputs[i])
    nt.links.new(comb.outputs[0], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.25


def net_mask(nt, bsdf, tile):
    # Preview only: the baked maps come from net_mask_maps, which is analytic and exact.
    bsdf.inputs["Roughness"].default_value = 0.8


NET_CELL = 0.12  # stadium nets: 120 mm square mesh
NET_CORD = 0.0056  # 5.6 mm braided match-grade polypropylene cord (legible 3-ply braid at 1-4 m)
NET_KNOT = 0.0145  # 14.5 mm diamond-tucked knot domes at intersections


def net_mask_maps(res, tile):
    """Knotted square net as coverage, normal and AO, computed per pixel rather than baked from nodes.

    A thresholded node mask gave hard-edged flat ribbons; here each cord has subtle organic hand-knotted
    micro-wobble (breaking rigid laser-wire straightness while staying 100% periodic across the tile),
    strong 3-ply twisted braid helical relief, cylindrical strand normals, and diamond-tucked knot domes.
    """
    m = (np.arange(res) + 0.5) / res * tile
    x, y = np.meshgrid(m, m)
    px = tile / res
    # Periodic organic hand-tensioned cord micro-wobble (±0.85 mm) seamlessly wrapping at tile boundaries.
    wob_x = 0.00085 * np.sin(2 * np.pi * y / tile * 2.0 + 0.7 * np.sin(2 * np.pi * x / tile))
    wob_y = 0.00085 * np.sin(2 * np.pi * x / tile * 2.0 + 0.9 * np.cos(2 * np.pi * y / tile))
    xw = x + wob_x
    yw = y + wob_y
    ox = np.mod(xw, NET_CELL) - NET_CELL / 2
    oy = np.mod(yw, NET_CELL) - NET_CELL / 2
    dx = np.abs(ox)
    dy = np.abs(oy)
    # Three-ply twisted braid swells slightly along its 8.5 mm pitch for organic fibrous edges up close.
    ply_v = np.cos(2 * np.pi * (y / 0.0085 + ox / NET_CORD * 1.6))
    ply_h = np.cos(2 * np.pi * (x / 0.0085 + oy / NET_CORD * 1.6))
    r_v = (NET_CORD / 2) * (1.0 + 0.08 * ply_v)
    r_h = (NET_CORD / 2) * (1.0 + 0.08 * ply_h)

    def cover(d, radius):
        return np.clip((radius - d) / px + 0.5, 0.0, 1.0)

    cx, cy = cover(dx, r_v), cover(dy, r_h)
    # Diamond-tucked braided knot dome (slight L1/L2 blend reads as real tied polypropylene knot, not a circle dot).
    knot_d = 0.82 * np.hypot(dx, dy) + 0.22 * (dx + dy)
    knot_r = NET_KNOT / 2
    ck = cover(knot_d, knot_r)
    coverage = np.maximum(np.maximum(cx, cy), ck)
    # Cylindrical strand normals + helical 3-ply braid twist perturbation.
    nx = np.where(dx < r_v, np.sign(ox) * np.clip(dx / np.maximum(r_v, 1e-5), 0, 1), 0.0)
    ny = np.where(dy < r_h, np.sign(oy) * np.clip(dy / np.maximum(r_h, 1e-5), 0, 1), 0.0)
    twist_nx = np.where(cx >= cy, 0.22 * np.sin(2 * np.pi * (y / 0.0085 + ox / NET_CORD * 1.6)), 0.0)
    twist_ny = np.where(cy > cx, 0.22 * np.sin(2 * np.pi * (x / 0.0085 + oy / NET_CORD * 1.6)), 0.0)
    kx = ox / knot_r
    ky = oy / knot_r
    in_knot = ck > 0.5
    nx = np.where(in_knot, np.clip(kx, -1, 1) * 0.82, np.where(cx >= cy, np.clip(nx + twist_nx, -0.95, 0.95), 0.0))
    ny = np.where(in_knot, np.clip(ky, -1, 1) * 0.82, np.where(cy > cx, np.clip(ny + twist_ny, -0.95, 0.95), 0.0))
    nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0.05, 1))
    normal = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5, np.ones_like(nx)], -1)
    twist = np.where(cx >= cy, 0.5 + 0.5 * ply_v, 0.5 + 0.5 * ply_h)
    # Pinch shadow right where each cord enters the knot collar + crisp helical groove AO along the 3-ply braid.
    knot_pinch = np.exp(-((knot_d - knot_r * 1.15) / 0.0032) ** 2) * (1.0 - ck) * np.maximum(cx, cy)
    ao = np.clip(0.70 + 0.30 * np.maximum(nz, 0) - 0.18 * twist * (1 - in_knot) - 0.22 * knot_pinch, 0.28, 1.0)
    albedo = np.stack([coverage, coverage, coverage, np.ones_like(coverage)], -1)
    return albedo, normal, ao


LIBRARY = {
    # id: (recipe, tile metres, metallic)
    "concrete": (concrete, 2.0, 0.0),
    "painted_steel": (painted_steel, 1.0, 0.0),
    "galvanized": (galvanized, 1.0, 1.0),
    "seat_plastic": (seat_plastic, 0.5, 0.0),
    "roof_sheet": (roof_sheet, 1.0, 0.0),
    "rubber_floor": (rubber_floor, 1.0, 0.0),
    "net_mask": (net_mask, 0.48, 0.0),
}


def build_material(mid):
    recipe, tile, _metal = LIBRARY[mid]
    mat = bpy.data.materials.get("kit." + mid) or bpy.data.materials.new("kit." + mid)
    nt, bsdf = _nodes(mat)
    recipe(nt, bsdf, tile)
    mat["fe_material"] = mid
    mat["fe_tile_m"] = tile
    return mat


# ---- baking -----------------------------------------------------------------------------------------


def _seamless(img):
    """Cross-fade with a half-period roll: edges come from the rolled copy's continuous interior."""
    h, w = img.shape[:2]
    rolled = np.roll(np.roll(img, h // 2, 0), w // 2, 1)
    y = np.abs(np.linspace(-1, 1, h))[:, None]
    x = np.abs(np.linspace(-1, 1, w))[None, :]
    edge = np.clip((np.maximum(x, y) - 0.55) / 0.4, 0, 1)
    edge = edge * edge * (3 - 2 * edge)
    return img * (1 - edge[..., None]) + rolled * edge[..., None]


def _bsdf_source(nt, socket_name):
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    sock = bsdf.inputs[socket_name]
    return (sock.links[0].from_socket if sock.links else None), sock.default_value


def _bake(obj, mat, kind, res):
    """Colour and roughness go through an emission shader: a DIFFUSE bake would zero the colour of metals."""
    img = bpy.data.images.new(f"bake_{kind}", res, res, float_buffer=True)
    img.colorspace_settings.name = "Non-Color"
    nt = mat.node_tree
    node = nt.nodes.new("ShaderNodeTexImage")
    node.image = img
    nt.nodes.active = node
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    surface = out.inputs["Surface"].links[0].from_socket
    if kind == "normal":
        bpy.context.scene.render.bake.normal_space = "TANGENT"
        bpy.ops.object.bake(type="NORMAL")
    else:
        src, default = _bsdf_source(nt, "Base Color" if kind == "color" else "Roughness")
        emit = nt.nodes.new("ShaderNodeEmission")
        if src is not None:
            nt.links.new(src, emit.inputs["Color"])
        elif kind == "color":
            emit.inputs["Color"].default_value = default
        else:
            emit.inputs["Color"].default_value = (default, default, default, 1)
        nt.links.new(emit.outputs[0], out.inputs["Surface"])
        bpy.ops.object.bake(type="EMIT")
        nt.links.new(surface, out.inputs["Surface"])
        nt.nodes.remove(emit)
    px = np.array(img.pixels[:], dtype=np.float32).reshape(res, res, 4)
    nt.nodes.remove(node)
    bpy.data.images.remove(img)
    return px


def bake_library(out_dir, res=RES, only=None):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 8
    bpy.ops.mesh.primitive_plane_add(size=1.0)
    plane = bpy.context.active_object
    os.makedirs(out_dir, exist_ok=True)
    manifest = {}
    for mid, (_r, tile, metal) in LIBRARY.items():
        if only is not None and mid not in only:
            continue
        if mid == "net_mask":
            albedo, normal, ao = net_mask_maps(res, tile)
            # The runtime samples every kit albedo as sRGB; encoding coverage the same way keeps the decoded alpha linear.
            write_png(os.path.join(out_dir, f"{mid}_albedo.png"), albedo, srgb=True)
            orm = np.stack([ao, np.full((res, res), 0.8), np.zeros((res, res)), np.ones((res, res))], -1)
            write_png(os.path.join(out_dir, f"{mid}_orm.png"), orm, srgb=False)
            write_png(os.path.join(out_dir, f"{mid}_normal.png"), normal, srgb=False)
            manifest[mid] = {"tileMetres": tile, "metallic": metal}
            print("generated", mid)
            continue
        mat = build_material(mid)
        plane.data.materials.clear()
        plane.data.materials.append(mat)
        color = _seamless(_bake(plane, mat, "color", res))
        rough = _seamless(_bake(plane, mat, "rough", res))
        normal = _bake(plane, mat, "normal", res)
        # Normals are blended in vector space then renormalised so the seam stays a valid unit normal.
        n = _seamless(normal[..., :3] * 2 - 1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True) + 1e-8
        normal[..., :3] = n * 0.5 + 0.5
        write_png(os.path.join(out_dir, f"{mid}_albedo.png"), color, srgb=True)
        orm = np.stack([np.ones((res, res)), rough[..., 0], np.full((res, res), metal), np.ones((res, res))], -1)
        write_png(os.path.join(out_dir, f"{mid}_orm.png"), orm, srgb=False)
        write_png(os.path.join(out_dir, f"{mid}_normal.png"), normal, srgb=False)
        manifest[mid] = {"tileMetres": tile, "metallic": metal}
        print("baked", mid)
    bpy.data.objects.remove(plane)
    return manifest


def write_png(path, px, srgb):
    res_y, res_x = px.shape[:2]
    data = np.clip(px, 0, 1)
    if srgb:
        rgb = data[..., :3]
        data = data.copy()
        data[..., :3] = np.where(rgb <= 0.0031308, rgb * 12.92, 1.055 * np.power(rgb, 1 / 2.4) - 0.055)
    img = bpy.data.images.new("out", res_x, res_y, alpha=True)
    img.colorspace_settings.name = "Non-Color"
    img.pixels[:] = data.astype(np.float32).ravel()
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
