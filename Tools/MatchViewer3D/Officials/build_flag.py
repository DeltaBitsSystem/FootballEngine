"""Assistant referee's flag: 0.5 m handle and a 0.40 x 0.36 m cloth quartered in two colours.

    blender -b --factory-startup --python Tools/MatchViewer3D/Officials/build_flag.py

Origin is the grip point; the handle runs along +Z so the runtime parents it to the hand bone with a fixed
offset. The cloth carries `_REGION` (0 handle, 1 colour A, 2 colour B) and `_WAVE` (0 at the pole, 1 at the
free edge) so the shader can flutter it without a simulation.
Output: FootballEngine.Client/Assets/MatchViewer/Officials/{flag.glb, flag.json}.
"""
import hashlib
import json
import math
import os

import bmesh
import bpy

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT = os.path.join(ROOT, "FootballEngine.Client", "Assets", "MatchViewer", "Officials")

bpy.ops.wm.read_factory_settings(use_empty=True)
os.makedirs(OUT, exist_ok=True)
bm = bmesh.new()
region = bm.verts.layers.float.new("_region")
wave = bm.verts.layers.float.new("_wave")


def add_lathe(profile, reg_fn, sides=16, cap_bottom=False, cap_top=False):
    rings = []
    for z, r in profile:
        reg = reg_fn(z)
        ring = []
        for i in range(sides):
            ang = 2.0 * math.pi * i / sides
            v = bm.verts.new((r * math.cos(ang), r * math.sin(ang), z))
            v[region] = reg
            v[wave] = 0.0
            ring.append(v)
        rings.append(ring)
    for k in range(len(rings) - 1):
        r0, r1 = rings[k], rings[k + 1]
        for i in range(sides):
            j = (i + 1) % sides
            f = bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
            f.smooth = True
    if cap_bottom:
        c = bm.verts.new((0.0, 0.0, profile[0][0] - 0.001))
        c[region] = reg_fn(profile[0][0])
        c[wave] = 0.0
        for i in range(sides):
            j = (i + 1) % sides
            f = bm.faces.new((rings[0][j], rings[0][i], c))
            f.smooth = True
    if cap_top:
        c = bm.verts.new((0.0, 0.0, profile[-1][0] + 0.001))
        c[region] = reg_fn(profile[-1][0])
        c[wave] = 0.0
        for i in range(sides):
            j = (i + 1) % sides
            f = bm.faces.new((rings[-1][i], rings[-1][j], c))
            f.smooth = True


# Slim 25 mm ribbed EVA foam grip (-0.095..+0.042), compact ferrule collar, 6.8 cm exposed satin anodized shaft,
# low-profile swivel retaining collars, and flat-domed blunt rubber stopper end-cap (no ornamental finial).
grip_profile = [
    (-0.096, 0.0095),
    (-0.093, 0.0120),
]
# Tactile ergonomic grip grooves along the EVA foam cylinder
for k in range(6):
    zg = -0.082 + k * 0.020
    grip_profile.extend([
        (zg, 0.0126),
        (zg + 0.004, 0.0119),
        (zg + 0.008, 0.0126),
    ])
grip_profile.extend([
    (0.040, 0.0124),
    (0.044, 0.0112),
    (0.048, 0.0068),
    (0.052, 0.0058),
    (0.112, 0.0056),
    # Low-profile lower swivel retaining ring
    (0.114, 0.0078),
    (0.119, 0.0078),
    (0.121, 0.0055),
    (0.474, 0.0054),
    # Low-profile upper swivel retaining ring + blunt flat-domed rubber stopper cap
    (0.476, 0.0078),
    (0.483, 0.0076),
    (0.486, 0.0062),
    (0.488, 0.0032),
])
add_lathe(grip_profile, lambda _z: 0.0, sides=16, cap_bottom=True, cap_top=True)

# Real cloth pole sleeve wrapping cleanly around the slim shaft (upper half colourA=1, lower half colourB=2)
SLEEVE_R = 0.0074
SLEEVE_BOT, SLEEVE_MID, SLEEVE_TOP = 0.119, 0.298, 0.476
add_lathe([
    (SLEEVE_BOT, 0.0060),
    (SLEEVE_BOT + 0.004, SLEEVE_R),
    (SLEEVE_MID, SLEEVE_R),
], lambda _z: 2.0, sides=14)
add_lathe([
    (SLEEVE_MID, SLEEVE_R),
    (SLEEVE_TOP - 0.004, SLEEVE_R),
    (SLEEVE_TOP, 0.0060),
], lambda _z: 1.0, sides=14)


def cloth_pos(u, t):
    # Genuine resting nylon gravity drape with pronounced diagonal hang and multi-fold S-waves so neither
    # silhouette nor shadow reads as a rigid rectangular card; starts cleanly inside sleeve tangent (zero gap).
    wave1 = 0.032 * (u ** 1.15) * math.sin(u * math.pi * 1.65 + t * 1.65)
    wave2 = 0.012 * (u ** 1.6) * math.cos(u * math.pi * 3.15 - t * 2.25)
    # Subtle stitched cross-seam ridge where the 4 sewn quadrants meet
    seam_ridge = 0.0012 * (math.exp(-((u - 0.5) / 0.018) ** 2) + math.exp(-((t - 0.5) / 0.018) ** 2))
    ripple = wave1 + wave2 + seam_ridge
    # Realistic gravity drape: top edge sags smoothly outward (-0.026 m), bottom free corner drops -0.068 m
    droop = -(0.026 + 0.042 * t) * (u ** 1.65)
    # Length-preserving horizontal pullback so draped cloth doesn't stretch
    pullback = -0.016 * (u ** 1.8) * (0.4 + 0.6 * t)
    corner_tuck = -0.005 * (u ** 4) * ((2.0 * t - 1.0) ** 4)
    return (SLEEVE_R - 0.0005 + (0.40 + pullback + corner_tuck) * u,
            ripple,
            (SLEEVE_TOP - 0.002) - (SLEEVE_TOP - SLEEVE_BOT - 0.004) * t + droop)


# Build 4 sewn quadrants with seam-split vertices at u=0.5 and t=0.5 so `_region` stays razor-sharp across the centre.
qnu, qnv = 6, 5
for qx in range(2):
    for qy in range(2):
        reg = 1.0 if qx == qy else 2.0
        qgrid = []
        for j in range(qnv + 1):
            row = []
            t = 0.5 * qy + 0.5 * (j / qnv)
            for i in range(qnu + 1):
                u = 0.5 * qx + 0.5 * (i / qnu)
                v = bm.verts.new(cloth_pos(u, t))
                v[region] = reg
                v[wave] = u
                row.append(v)
            qgrid.append(row)
        for j in range(qnv):
            for i in range(qnu):
                f = bm.faces.new((qgrid[j][i], qgrid[j][i + 1], qgrid[j + 1][i + 1], qgrid[j + 1][i]))
                f.smooth = True

me = bpy.data.meshes.new("assistant_flag")
bm.to_mesh(me)
bm.free()
obj = bpy.data.objects.new("assistant_flag", me)
bpy.context.scene.collection.objects.link(obj)
glb = os.path.join(OUT, "flag.glb")
bpy.ops.export_scene.gltf(filepath=glb, export_format="GLB", export_yup=True, export_attributes=True,
                          export_materials="NONE")
meta = {"schema": 1, "node": "assistant_flag", "grip": "origin; handle along +Y (glTF)", "regions": ["handle", "colourA", "colourB"],
        "triangles": sum(len(p.vertices) - 2 for p in me.polygons), "doubleSided": True,
        "files": {"flag.glb": hashlib.sha256(open(glb, "rb").read()).hexdigest()},
        "source": "Tools/MatchViewer3D/Officials/build_flag.py", "provenance": "Original FootballEngine content."}
json.dump(meta, open(os.path.join(OUT, "flag.json"), "w"), indent=1)
print("exported", glb, meta["triangles"])
